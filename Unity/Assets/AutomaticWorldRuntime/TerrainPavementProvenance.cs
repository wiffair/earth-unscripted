using System;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        public enum TerrainSideDecisionKind : byte { Closed,PassageProtected,UnknownPhysicalOwner,OriginalNotAdjacent,NeighborOwned,Unpaired,UnrepresentableCrossing }
        public readonly struct TerrainSideClosureDecision
        {
            public readonly TerrainSideDecisionKind kind;public readonly float ax,az,bx,bz,lowA,lowB,highA,highB;
            public readonly int firstInputOffset,lastInputOffset,ownerRoadReference;public readonly bool firstFromHalo,lastFromHalo,ownerFromHalo;
            public TerrainSideClosureDecision(TerrainSideDecisionKind status,Vector3 a,Vector3 b,float loA,float loB,float hiA,float hiB,int first,int last,int owner,bool firstHalo,bool lastHalo,bool ownerHalo)
            {kind=status;ax=a.x;az=a.z;bx=b.x;bz=b.z;lowA=loA;lowB=loB;highA=hiA;highB=hiB;firstInputOffset=first;lastInputOffset=last;ownerRoadReference=owner;firstFromHalo=firstHalo;lastFromHalo=lastHalo;ownerFromHalo=ownerHalo;}
        }
        public enum TerrainSourcePrimitiveKind : byte { Unknown,NaturalSurface,PortalFloor,PortalBank,ClearanceRetainingFace }
        public readonly struct TerrainSourcePrimitive
        {
            public readonly TerrainSourcePrimitiveKind kind;public readonly float cellX,cellZ;
            public TerrainSourcePrimitive(TerrainSourcePrimitiveKind type,float x,float z){kind=type;cellX=x;cellZ=z;}
        }
        public readonly struct TerrainFinalBoundaryOrigin
        {
            // Refers to the exact supplied roadTop entry and its original
            // AB/BC/CA edge. This survives rounded clipping intersections.
            public readonly bool hasRoad,physicalCandidate;public readonly int roadReference,edge;
            public TerrainFinalBoundaryOrigin(int reference,int sourceEdge,bool physical=false){hasRoad=true;physicalCandidate=physical;roadReference=reference;edge=sourceEdge;}
        }
        public readonly struct TerrainFinalRegionOrigin
        {
            public readonly int inputTriangleIndexOffset;public readonly bool transformed;
            public readonly TerrainSourcePrimitive primitive;
            public readonly TerrainFinalBoundaryOrigin ab,bc,ca;
            public TerrainFinalRegionOrigin(int offset,bool changed,TerrainSourcePrimitive source,TerrainFinalBoundaryOrigin edgeAB=default,TerrainFinalBoundaryOrigin edgeBC=default,TerrainFinalBoundaryOrigin edgeCA=default)
            {inputTriangleIndexOffset=offset;transformed=changed;primitive=source;ab=edgeAB;bc=edgeBC;ca=edgeCA;}
        }
        // Prerequisite only: these facts describe emitted triangle ownership.
        // They do not certify a complete passage inventory or authorize a wall.
        public enum TerrainPavementEdgeKind : byte
        { Unknown,Internal,RibbonSide,ArtificialClip,SourceClipPhysicalUnknown,ProducerRangeCap }
        public enum TerrainPassageHeightPolicy : byte
        { Unknown,GameplayRoadClearance,SourceTunnelClearance,GameplayRailClearance,RuntimeTunnelEnvelope }
        public readonly struct TerrainPavementSourceSlice
        {
            public readonly bool hasSource,clipped;public readonly int tileX,tileZ;
            public readonly float west,south,east,north;
            public TerrainPavementSourceSlice(bool known,int x,int z,bool clip,float minX,float minZ,float maxX,float maxZ)
            {hasSource=known;tileX=x;tileZ=z;clipped=clip;west=minX;south=minZ;east=maxX;north=maxZ;}
        }
        public readonly struct TerrainPavementProvenance
        {
            public readonly string sourceId,level;public readonly int layer;public readonly TerrainPavementSourceSlice sourceSlice;
            public readonly bool bridge,tunnel;public readonly float passageHeight;
            public readonly TerrainPassageHeightPolicy heightPolicy;
            public readonly TerrainPavementEdgeKind ab,bc,ca;
            public bool HasPassage=>heightPolicy!=TerrainPassageHeightPolicy.Unknown&&passageHeight>0;
            public TerrainPavementProvenance(string source,int sourceLayer,string sourceLevel,bool isBridge,bool isTunnel,
                float headroom,TerrainPassageHeightPolicy policy,TerrainPavementEdgeKind edgeAB,TerrainPavementEdgeKind edgeBC,TerrainPavementEdgeKind edgeCA,TerrainPavementSourceSlice slice=default)
            {sourceSlice=slice;sourceId=source;layer=sourceLayer;level=sourceLevel;bridge=isBridge;tunnel=isTunnel;passageHeight=headroom;heightPolicy=policy;ab=edgeAB;bc=edgeBC;ca=edgeCA;}
            public TerrainPavementProvenance WithEdges(TerrainPavementEdgeKind edgeAB,TerrainPavementEdgeKind edgeBC,TerrainPavementEdgeKind edgeCA)
                =>new TerrainPavementProvenance(sourceId,layer,level,bridge,tunnel,passageHeight,heightPolicy,edgeAB,edgeBC,edgeCA,sourceSlice);
            public TerrainPavementProvenance WithPassageHeight(float height,TerrainPassageHeightPolicy policy)
                =>new TerrainPavementProvenance(sourceId,layer,level,bridge,tunnel,height,policy,ab,bc,ca,sourceSlice);
            public TerrainPavementProvenance WithSourceSlice(TerrainPavementSourceSlice slice)
                =>new TerrainPavementProvenance(sourceId,layer,level,bridge,tunnel,passageHeight,heightPolicy,ab,bc,ca,slice);
        }
        static TerrainPavementProvenance TerrainRoadProvenance(Feature feature,TerrainPavementEdgeKind ab,TerrainPavementEdgeKind bc,TerrainPavementEdgeKind ca)
        {
            // 4.8m is the existing building/road gameplay exclusion policy, not
            // surveyed headroom. A valid authored tunnel clearance takes priority.
            bool sourceTunnel=feature.tunnel&&feature.tunnelClearance>0&&!float.IsNaN(feature.tunnelClearance)&&!float.IsInfinity(feature.tunnelClearance);
            return new TerrainPavementProvenance(string.IsNullOrEmpty(feature.sourceId)?feature.id:feature.sourceId,feature.layer,feature.level,feature.bridge,feature.tunnel,
                sourceTunnel?feature.tunnelClearance:4.8f,sourceTunnel?TerrainPassageHeightPolicy.SourceTunnelClearance:TerrainPassageHeightPolicy.GameplayRoadClearance,ab,bc,ca);
        }
        static bool TerrainEdgeWithinOriginal(Vector3 p,Vector3 q,Vector3 a,Vector3 b)
        {
            // Float32 emitted positions remain authoritative. Exact double
            // collinearity is intentionally conservative: an ambiguous rounded
            // clipping intersection becomes Unknown, never a physical side.
            double dx=(double)b.x-a.x,dz=(double)b.z-a.z;
            double px=(double)p.x-a.x,pz=(double)p.z-a.z,qx=(double)q.x-a.x,qz=(double)q.z-a.z;
            double length=dx*dx+dz*dz;if(length==0||dx*pz-dz*px!=0||dx*qz-dz*qx!=0)return false;
            double first=px*dx+pz*dz,last=qx*dx+qz*dz;return first>=0&&first<=length&&last>=0&&last<=length;
        }
        static TerrainPavementEdgeKind ClassifyTerrainPavementEdge(Batch batch,Vector3 p,Vector3 q,Vector3 a,Vector3 b,Vector3 c,TerrainPavementProvenance provenance)
        {
            var kind=TerrainEdgeWithinOriginal(p,q,a,b)?provenance.ab:
                TerrainEdgeWithinOriginal(p,q,b,c)?provenance.bc:
                TerrainEdgeWithinOriginal(p,q,c,a)?provenance.ca:TerrainPavementEdgeKind.Unknown;
            if(batch.TerrainEdgeOnSourceClip(p,q))return kind==TerrainPavementEdgeKind.RibbonSide?
                TerrainPavementEdgeKind.SourceClipPhysicalUnknown:TerrainPavementEdgeKind.ArtificialClip;
            return kind;
        }
    }
}
