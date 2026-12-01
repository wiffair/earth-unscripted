using System;
using System.Collections.Generic;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        sealed class TerrainSideEdge
        {
            public Vector3 a,b,third;public int triangle;public bool owned;public TerrainFinalBoundaryOrigin boundary;
            public IReadOnlyList<Vector3> sourceVertices,cutRoadVertices;public IReadOnlyList<int> sourceIndices;public IReadOnlyList<PavementTriangleRef> cutRoads;
            public TerrainFinalRegionOrigin origin;
        }
        readonly struct TerrainSidePoint
        {public readonly double t,y;public TerrainSidePoint(double along,double height){t=along;y=height;}}
        static double TerrainSideCross(Vector3 a,Vector3 b,Vector3 p)
            =>((double)b.x-a.x)*((double)p.z-a.z)-((double)b.z-a.z)*((double)p.x-a.x);
        static bool TerrainSideWithin(Vector3 p,Vector3 a,Vector3 b)
        {
            if(TerrainSideCross(a,b,p)!=0)return false;
            double dx=(double)b.x-a.x,dz=(double)b.z-a.z,s=((double)p.x-a.x)*dx+((double)p.z-a.z)*dz;
            return s>=0&&s<=dx*dx+dz*dz;
        }
        static bool TerrainSideSameXZ(Vector3 a,Vector3 b)=>a.x==b.x&&a.z==b.z;
        static double TerrainSideParameter(Vector3 p,Vector3 a,Vector3 b)
            =>Math.Abs((double)b.x-a.x)>=Math.Abs((double)b.z-a.z)?((double)p.x-a.x)/((double)b.x-a.x):((double)p.z-a.z)/((double)b.z-a.z);
        static float TerrainSideHeight(TerrainSideEdge edge,Vector3 p)
        {double t=TerrainSideParameter(p,edge.a,edge.b);return (float)(edge.a.y+((double)edge.b.y-edge.a.y)*t);}
        static bool TerrainSideCollinear3D(Vector3 a,Vector3 b,Vector3 p)
        {
            double x=(double)b.x-a.x,y=(double)b.y-a.y,z=(double)b.z-a.z;
            double px=(double)p.x-a.x,py=(double)p.y-a.y,pz=(double)p.z-a.z;
            return x*py-y*px==0&&x*pz-z*px==0&&y*pz-z*py==0;
        }
        static bool TerrainSideOriginalAdjacency(TerrainSideEdge a,TerrainSideEdge b,Vector3 p,Vector3 q)
        {
            if(a.origin.primitive.kind!=TerrainSourcePrimitiveKind.NaturalSurface||b.origin.primitive.kind!=TerrainSourcePrimitiveKind.NaturalSurface)return false;
            int first=a.origin.inputTriangleIndexOffset,last=b.origin.inputTriangleIndexOffset;
            if(ReferenceEquals(a.sourceVertices,b.sourceVertices)&&first==last)return true;
            // Different input primitives must have a real common original 3D
            // edge. Co-projected stacked surfaces are not neighboring soil.
            for(int i=0;i<3;i++)for(int j=0;j<3;j++)
            {
                var aa=a.sourceVertices[a.sourceIndices[first+i]];var ab=a.sourceVertices[a.sourceIndices[first+(i+1)%3]];
                var ba=b.sourceVertices[b.sourceIndices[last+j]];var bb=b.sourceVertices[b.sourceIndices[last+(j+1)%3]];
                bool same=(aa.Equals(ba)&&ab.Equals(bb))||(aa.Equals(bb)&&ab.Equals(ba));
                if((same||(TerrainSideCollinear3D(aa,ab,ba)&&TerrainSideCollinear3D(aa,ab,bb)))&&
                    TerrainSideWithin(p,aa,ab)&&TerrainSideWithin(q,aa,ab)&&TerrainSideWithin(p,ba,bb)&&TerrainSideWithin(q,ba,bb))return true;
            }
            return false;
        }
        static TerrainPavementEdgeKind TerrainSideKind(PavementTriangleRef road,int edge)
            =>edge==0?road.provenance.ab:edge==1?road.provenance.bc:road.provenance.ca;
        static bool TerrainSidePhysical(TerrainFinalBoundaryOrigin origin,IReadOnlyList<PavementTriangleRef> roads)
        {
            if(!origin.hasRoad||origin.roadReference<0||origin.roadReference>=roads.Count)return false;
            var road=roads[origin.roadReference];return road.clearsTerrain&&road.provenance.HasPassage&&road.provenance.sourceSlice.hasSource&&
                !road.provenance.bridge&&!road.provenance.tunnel&&TerrainSideKind(road,origin.edge)==TerrainPavementEdgeKind.RibbonSide;
        }
        static bool TerrainSideSameTriangle(PavementTriangleRef a,IReadOnlyList<Vector3> firstVertices,PavementTriangleRef b,IReadOnlyList<Vector3> lastVertices)
        {
            if(a.provenance.heightPolicy!=b.provenance.heightPolicy||a.provenance.passageHeight!=b.provenance.passageHeight||a.provenance.sourceId!=b.provenance.sourceId||a.provenance.layer!=b.provenance.layer||a.provenance.level!=b.provenance.level||
                a.provenance.bridge!=b.provenance.bridge||a.provenance.tunnel!=b.provenance.tunnel)return false;
            for(int i=0;i<3;i++){bool found=false;for(int j=0;j<3;j++)found|=firstVertices[a.vertex+i].Equals(lastVertices[b.vertex+j]);if(!found)return false;}return true;
        }
        static bool TerrainSidePassageInterval(Vector3 p,Vector3 q,Vector3 a,Vector3 b,Vector3 c,out double lo,out double hi)
        {
            lo=0;hi=1;double winding=TerrainSideCross(a,b,c);if(winding==0)return false;
            var corners=new[]{a,b,c};
            for(int edge=0;edge<3;edge++)
            {
                double before=TerrainSideCross(corners[edge],corners[(edge+1)%3],p)*Math.Sign(winding);
                double after=TerrainSideCross(corners[edge],corners[(edge+1)%3],q)*Math.Sign(winding);
                if(before<0&&after<0)return false;if(before>=0&&after>=0)continue;
                double t=before/(before-after);if(before<0)lo=Math.Max(lo,t);else hi=Math.Min(hi,t);if(hi<=lo)return false;
            }
            return hi>lo;
        }
        static void TerrainSideSplit(List<TerrainSidePoint> polygon,double tSlope,double ySlope,double offset,out List<TerrainSidePoint> inside,out List<TerrainSidePoint> outside)
        {
            inside=new List<TerrainSidePoint>();outside=new List<TerrainSidePoint>();var previous=polygon[polygon.Count-1];double before=previous.t*tSlope+previous.y*ySlope+offset;
            foreach(var next in polygon)
            {
                double after=next.t*tSlope+next.y*ySlope+offset;bool a=before>=0,b=after>=0;
                if(a!=b){double f=before/(before-after);var point=new TerrainSidePoint(previous.t+(next.t-previous.t)*f,previous.y+(next.y-previous.y)*f);inside.Add(point);outside.Add(point);}
                if(b)inside.Add(next);else outside.Add(next);previous=next;before=after;
            }
        }
        static bool TerrainSideHasArea(List<TerrainSidePoint> polygon)
        {
            if(polygon.Count<3)return false;var a=polygon[0];double area=0;
            for(int i=1;i+1<polygon.Count;i++)area+=(polygon[i].t-a.t)*(polygon[i+1].y-a.y)-(polygon[i].y-a.y)*(polygon[i+1].t-a.t);
            return Math.Abs(area)>1e-10;
        }
        static List<List<TerrainSidePoint>> TerrainSideSubtractVolume(List<List<TerrainSidePoint>> pieces,double lo,double hi,double bottom,double bottomSlope,double top,double topSlope)
        {
            var output=new List<List<TerrainSidePoint>>();var planes=new[]{new[]{1d,0d,-lo},new[]{-1d,0d,hi},new[]{-bottomSlope,1d,-bottom},new[]{topSlope,-1d,top}};
            foreach(var piece in pieces)
            {
                var inner=piece;
                foreach(var plane in planes)
                {
                    TerrainSideSplit(inner,plane[0],plane[1],plane[2],out var kept,out var removed);if(TerrainSideHasArea(removed))output.Add(removed);
                    if(!TerrainSideHasArea(kept)){inner=null;break;}inner=kept;
                }
                // The inner polygon is the actual forbidden passage envelope.
            }
            return output;
        }
        static void RecordTerrainSideDecision(TerrainPavementResult result,TerrainSideDecisionKind kind,TerrainSideEdge a,TerrainSideEdge b,TerrainSideEdge owner,Vector3 p,Vector3 q,float ap,float aq,float bp,float bq)
        {
            if(result.sideDecisions.Count>=256){result.sideDecisionDrops++;return;}
            result.sideDecisions.Add(new TerrainSideClosureDecision(kind,p,q,Mathf.Min(ap,bp),Mathf.Min(aq,bq),Mathf.Max(ap,bp),Mathf.Max(aq,bq),a.origin.inputTriangleIndexOffset,b?.origin.inputTriangleIndexOffset??-1,owner?.boundary.roadReference??-1,!a.owned,b!=null&&!b.owned,owner!=null&&!owner.owned));
        }
        static void AppendTerrainSideClosures(TerrainPavementResult result,IReadOnlyList<Vector3> terrain,IReadOnlyList<int> originalIndices,IReadOnlyList<Vector3> roadVertices,IReadOnlyList<PavementTriangleRef> roads,TerrainClosureInventoryReceipt inventory)
        {
            result.surfaceIndexCount=result.indices.Count;result.surfaceAddedVertexCount=result.addedVertices.Count;result.surfaceOriginCount=result.origins.Count;
            if(inventory==null||!inventory.complete){result.sideClosureFailure=inventory?.reason??"missing-complete-passage-inventory";return;}
            result.sideClosureAttempted=true;
            if(inventory.halo==null){result.sideClosureFailure="missing-unpublished-terrain-halo";return;}
            var edges=new List<TerrainSideEdge>();var grid=new Dictionary<Vector2Int,List<int>>();const float cell=4;bool edgeBudget=false;
            void AddEdges(TerrainPavementResult surface,IReadOnlyList<Vector3> input,IReadOnlyList<int> inputIndices,IReadOnlyList<Vector3> cutVertices,IReadOnlyList<PavementTriangleRef> cutRoads,bool owned)
            {
                Vector3 Point(int index)=>index<input.Count?input[index]:surface.addedVertices[index-input.Count];
                for(int triangle=0;triangle<surface.surfaceIndexCount/3;triangle++)
                {
                    var a=Point(surface.indices[triangle*3]);var b=Point(surface.indices[triangle*3+1]);var c=Point(surface.indices[triangle*3+2]);if(TerrainSideCross(a,b,c)==0)continue;
                    var points=new[]{a,b,c};var origin=surface.origins[triangle];var labels=new[]{origin.ab,origin.bc,origin.ca};
                    for(int e=0;e<3;e++)
                    {
                        var edge=new TerrainSideEdge{a=points[e],b=points[(e+1)%3],third=points[(e+2)%3],triangle=triangle,origin=origin,boundary=labels[e],owned=owned,sourceVertices=input,sourceIndices=inputIndices,cutRoadVertices=cutVertices,cutRoads=cutRoads};if(TerrainSideSameXZ(edge.a,edge.b))continue;
                        int x0=Mathf.FloorToInt(Mathf.Min(edge.a.x,edge.b.x)/cell),x1=Mathf.FloorToInt(Mathf.Max(edge.a.x,edge.b.x)/cell),z0=Mathf.FloorToInt(Mathf.Min(edge.a.z,edge.b.z)/cell),z1=Mathf.FloorToInt(Mathf.Max(edge.a.z,edge.b.z)/cell);
                        if(((long)x1-x0+1)*((long)z1-z0+1)>64){edgeBudget=true;return;}
                        int index=edges.Count;edges.Add(edge);for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){var key=new Vector2Int(x,z);if(!grid.TryGetValue(key,out var list))grid[key]=list=new List<int>();list.Add(index);}
                    }
                }
            }
            AddEdges(result,terrain,originalIndices,roadVertices,roads,true);
            var halo=inventory.halo;
            var haloSurface=ConstrainTerrainPavement(halo.terrainVertices,halo.terrainIndices,halo.roadVertices,halo.roadTop,halo.terrainOrigins);
            AddEdges(haloSurface,halo.terrainVertices,halo.terrainIndices,halo.roadVertices,halo.roadTop,false);
            if(edgeBudget){result.sideClosureFailure="side-edge-query-budget";return;}
            var passageGrid=new Dictionary<Vector2Int,List<int>>();
            for(int roadIndex=0;roadIndex<roads.Count;roadIndex++)
            {
                var road=roads[roadIndex];if(!road.provenance.HasPassage)continue;
                var a=roadVertices[road.vertex];var b=roadVertices[road.vertex+1];var c=roadVertices[road.vertex+2];
                int west=Mathf.FloorToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))/cell),east=Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))/cell);
                int south=Mathf.FloorToInt(Mathf.Min(a.z,Mathf.Min(b.z,c.z))/cell),north=Mathf.FloorToInt(Mathf.Max(a.z,Mathf.Max(b.z,c.z))/cell);
                if(((long)east-west+1)*((long)north-south+1)>16384){result.sideClosureFailure="passage-query-budget";return;}
                for(int z=south;z<=north;z++)for(int x=west;x<=east;x++)
                {var key=new Vector2Int(x,z);if(!passageGrid.TryGetValue(key,out var list))passageGrid[key]=list=new List<int>();list.Add(roadIndex);}
            }
            void EmitPair(TerrainSideEdge a,TerrainSideEdge b,TerrainSideEdge ownerEdge,Vector3 p,Vector3 q,float ap,float aq,float bp,float bq)
            {
                        // A boundary exactly on a chunk border is emitted by
                        // its final high-side owner only. Both jobs replay the
                        // same unpublished neighbor context; no chunk cap wall.
                        if((ap-bp)*(aq-bq)<0)
                        {
                            double t=((double)ap-bp)/(((double)ap-bp)-((double)aq-bq));
                            var crossing=new Vector3((float)(p.x+((double)q.x-p.x)*t),0,(float)(p.z+((double)q.z-p.z)*t));
                            if(TerrainSideSameXZ(crossing,p)||TerrainSideSameXZ(crossing,q)){result.unresolvedSideSegments++;RecordTerrainSideDecision(result,TerrainSideDecisionKind.UnrepresentableCrossing,a,b,ownerEdge,p,q,ap,aq,bp,bq);return;}
                            float y=(float)(ap+((double)aq-ap)*t);
                            EmitPair(a,b,ownerEdge,p,crossing,ap,y,bp,y);EmitPair(a,b,ownerEdge,crossing,q,y,aq,y,bq);return;
                        }
                        if(!(ap+aq>=bp+bq?a:b).owned){RecordTerrainSideDecision(result,TerrainSideDecisionKind.NeighborOwned,a,b,ownerEdge,p,q,ap,aq,bp,bq);return;}
                        double lowP=Math.Min(ap,bp),lowQ=Math.Min(aq,bq),highP=Math.Max(ap,bp),highQ=Math.Max(aq,bq);
                        var pieces=new List<List<TerrainSidePoint>>{new List<TerrainSidePoint>{new TerrainSidePoint(0,lowP),new TerrainSidePoint(1,lowQ),new TerrainSidePoint(1,highQ),new TerrainSidePoint(0,highP)}};
                        var owner=ownerEdge.cutRoads[ownerEdge.boundary.roadReference];
                        var passageCandidates=new HashSet<int>();
                        int west=Mathf.FloorToInt(Mathf.Min(p.x,q.x)/cell),east=Mathf.FloorToInt(Mathf.Max(p.x,q.x)/cell),south=Mathf.FloorToInt(Mathf.Min(p.z,q.z)/cell),north=Mathf.FloorToInt(Mathf.Max(p.z,q.z)/cell);
                        for(int z=south;z<=north;z++)for(int x=west;x<=east;x++)if(passageGrid.TryGetValue(new Vector2Int(x,z),out var refs))foreach(int candidate in refs)passageCandidates.Add(candidate);
                        foreach(int roadIndex in passageCandidates)
                        {
                            var road=roads[roadIndex];
                            if(!road.provenance.HasPassage||TerrainSideSameTriangle(owner,ownerEdge.cutRoadVertices,road,roadVertices))continue;
                            var ra=roadVertices[road.vertex];var rb=roadVertices[road.vertex+1];var rc=roadVertices[road.vertex+2];
                            if(!TerrainSidePassageInterval(p,q,ra,rb,rc,out double lo,out double hi))continue;
                            var normal=Vector3.Cross(rb-ra,rc-ra);if(normal.y==0)continue;
                            double Height(Vector3 at)=>ra.y-(double)normal.x/normal.y*((double)at.x-ra.x)-(double)normal.z/normal.y*((double)at.z-ra.z);
                            double h=Height(p),slope=Height(q)-h;pieces=TerrainSideSubtractVolume(pieces,lo,hi,h-.25,slope,h+road.provenance.passageHeight,slope);if(pieces.Count==0)break;
                            // A known upper bridge is not a soil owner. Protect
                            // the actual lower passage continuously up to its
                            // emitted deck top (a conservative bound beyond the
                            // underside), rather than creating an air cross-wall
                            // above the minimum gameplay vehicle headroom.
                            foreach(int upperIndex in passageCandidates)
                            {
                                var upper=roads[upperIndex];if(!upper.provenance.bridge||!upper.provenance.HasPassage)continue;
                                var ua=roadVertices[upper.vertex];var ub=roadVertices[upper.vertex+1];var uc=roadVertices[upper.vertex+2];
                                if(!TerrainSidePassageInterval(p,q,ua,ub,uc,out double upperLo,out double upperHi))continue;
                                double first=Math.Max(lo,upperLo),last=Math.Min(hi,upperHi);if(last<=first)continue;
                                var un=Vector3.Cross(ub-ua,uc-ua);if(un.y==0)continue;
                                double UpperHeight(Vector3 at)=>ua.y-(double)un.x/un.y*((double)at.x-ua.x)-(double)un.z/un.y*((double)at.z-ua.z);
                                double ceiling=UpperHeight(p),ceilingSlope=UpperHeight(q)-ceiling;
                                double mid=(first+last)*.5;if(ceiling+ceilingSlope*mid<=h+slope*mid+.65)continue;
                                pieces=TerrainSideSubtractVolume(pieces,first,last,h-.25,slope,ceiling,ceilingSlope);result.bridgeHollowProtections++;if(pieces.Count==0)break;
                            }
                            if(pieces.Count==0)break;
                        }
                        int before=result.sideClosureTriangles;
                        foreach(var piece in pieces)for(int t=1;t+1<piece.Count;t++)
                        {
                            Vector3 Convert(TerrainSidePoint point)=>new Vector3((float)(p.x+((double)q.x-p.x)*point.t),(float)point.y,(float)(p.z+((double)q.z-p.z)*point.t));
                            var va=Convert(piece[0]);var vb=Convert(piece[t]);var vc=Convert(piece[t+1]);if(Vector3.Cross(vb-va,vc-va).sqrMagnitude<1e-12f)continue;
                            // Explicit opposing triangles preserve visual and
                            // collider readability from both approach sides.
                            int first=terrain.Count+result.addedVertices.Count;result.addedVertices.Add(va);result.addedVertices.Add(vb);result.addedVertices.Add(vc);result.addedVertices.Add(vc);result.addedVertices.Add(vb);result.addedVertices.Add(va);
                            result.indices.Add(first);result.indices.Add(first+1);result.indices.Add(first+2);result.indices.Add(first+3);result.indices.Add(first+4);result.indices.Add(first+5);
                            var publishedOrigin=(ap+aq>=bp+bq?a:b).origin;
                            var generated=new TerrainFinalRegionOrigin(publishedOrigin.inputTriangleIndexOffset,true,new TerrainSourcePrimitive(TerrainSourcePrimitiveKind.ClearanceRetainingFace,publishedOrigin.primitive.cellX,publishedOrigin.primitive.cellZ));
                            result.origins.Add(generated);result.origins.Add(generated);result.sideClosureTriangles+=2;
                        }
                        if(result.sideClosureTriangles>before){result.closedSideSegments++;RecordTerrainSideDecision(result,TerrainSideDecisionKind.Closed,a,b,ownerEdge,p,q,ap,aq,bp,bq);}
                        else RecordTerrainSideDecision(result,TerrainSideDecisionKind.PassageProtected,a,b,ownerEdge,p,q,ap,aq,bp,bq);
            }
            var done=new HashSet<(float,float,float,float)>();int comparisons=0;
            for(int index=0;index<edges.Count;index++)
            {
                var edge=edges[index];var candidates=new HashSet<int>();int x0=Mathf.FloorToInt(Mathf.Min(edge.a.x,edge.b.x)/cell),x1=Mathf.FloorToInt(Mathf.Max(edge.a.x,edge.b.x)/cell),z0=Mathf.FloorToInt(Mathf.Min(edge.a.z,edge.b.z)/cell),z1=Mathf.FloorToInt(Mathf.Max(edge.a.z,edge.b.z)/cell);
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)if(grid.TryGetValue(new Vector2Int(x,z),out var list))foreach(int other in list)candidates.Add(other);
                var cuts=new List<Vector3>{edge.a,edge.b};
                foreach(int other in candidates)
                {
                    if(++comparisons>2000000){DiscardTerrainSideClosures(result);result.sideClosureFailure="side-arrangement-query-budget";return;}
                    var candidate=edges[other];if(TerrainSideWithin(candidate.a,edge.a,edge.b))cuts.Add(candidate.a);if(TerrainSideWithin(candidate.b,edge.a,edge.b))cuts.Add(candidate.b);
                }
                cuts.Sort((a,b)=>TerrainSideParameter(a,edge.a,edge.b).CompareTo(TerrainSideParameter(b,edge.a,edge.b)));
                for(int part=0;part+1<cuts.Count;part++)
                {
                    var p=cuts[part];var q=cuts[part+1];if(TerrainSideSameXZ(p,q))continue;
                    if(p.x>q.x||(p.x==q.x&&p.z>q.z)){var swap=p;p=q;q=swap;}
                    var key=(p.x,p.z,q.x,q.z);if(!done.Add(key))continue;
                    var left=new List<TerrainSideEdge>();var right=new List<TerrainSideEdge>();
                    foreach(int other in candidates)
                    {
                        var candidate=edges[other];if(!TerrainSideWithin(p,candidate.a,candidate.b)||!TerrainSideWithin(q,candidate.a,candidate.b))continue;
                        double side=TerrainSideCross(p,q,candidate.third);if(side>0)left.Add(candidate);else if(side<0)right.Add(candidate);
                    }
                    if(left.Count==0||right.Count==0)
                    {
                        foreach(var single in left.Count>0?left:right)if(single.owned&&TerrainSidePhysical(single.boundary,single.cutRoads))
                        {result.unresolvedSideSegments++;RecordTerrainSideDecision(result,TerrainSideDecisionKind.Unpaired,single,null,null,p,q,TerrainSideHeight(single,p),TerrainSideHeight(single,q),TerrainSideHeight(single,p),TerrainSideHeight(single,q));break;}
                    }
                    foreach(var a in left)foreach(var b in right)
                    {
                        if(!a.owned&&!b.owned)continue;
                        float ap=TerrainSideHeight(a,p),aq=TerrainSideHeight(a,q),bp=TerrainSideHeight(b,p),bq=TerrainSideHeight(b,q);
                        if(Math.Max(Math.Abs(ap-bp),Math.Abs(aq-bq))<.001f)continue;
                        if(!TerrainSideOriginalAdjacency(a,b,p,q)){result.unresolvedSideSegments++;RecordTerrainSideDecision(result,TerrainSideDecisionKind.OriginalNotAdjacent,a,b,null,p,q,ap,aq,bp,bq);continue;}
                        var ownerEdge=TerrainSidePhysical(a.boundary,a.cutRoads)?a:TerrainSidePhysical(b.boundary,b.cutRoads)?b:null;
                        if(ownerEdge==null){result.unresolvedSideSegments++;RecordTerrainSideDecision(result,TerrainSideDecisionKind.UnknownPhysicalOwner,a,b,null,p,q,ap,aq,bp,bq);continue;}
                        EmitPair(a,b,ownerEdge,p,q,ap,aq,bp,bq);
                    }
                }
            }
            if(result.unresolvedSideSegments>0)result.sideClosureFailure="unresolved-final-boundary-ownership";
        }
        static void DiscardTerrainSideClosures(TerrainPavementResult result)
        {
            if(result.indices.Count>result.surfaceIndexCount)result.indices.RemoveRange(result.surfaceIndexCount,result.indices.Count-result.surfaceIndexCount);
            if(result.addedVertices.Count>result.surfaceAddedVertexCount)result.addedVertices.RemoveRange(result.surfaceAddedVertexCount,result.addedVertices.Count-result.surfaceAddedVertexCount);
            if(result.origins.Count>result.surfaceOriginCount)result.origins.RemoveRange(result.surfaceOriginCount,result.origins.Count-result.surfaceOriginCount);
            result.sideClosureTriangles=0;result.closedSideSegments=0;
        }
    }
}
