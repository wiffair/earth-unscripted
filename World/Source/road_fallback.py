"""Bounded game-road closures proved by the unchanged physical fit.

The source is retained and every surviving road is rebuilt and validated.
Only exact infeasibility witnesses qualify, never timeouts or missing terrain.
"""
import numpy as np
from shapely.geometry import LineString

RECIPE='reported-road-closures-v2'
MAX_WAYS=16
MAX_LENGTH_METRES=1800.
MAX_EXTENT_METRES=700.
MAX_SERVICE_CONNECTOR_METRES=80.


def implicated_sources(features,matrix,limits,targets,weights,feature_nodes,audit):
    import optional_areas
    methods={'exact-local-subsystem','full-physical-model','exact-walking-crossing-subsystem'}
    if (audit.get('certificateMethod')in methods and
            0<audit.get('witnessRows',0)<=4096 and audit.get('conflictingSourceIds')):
        identities=set(audit['conflictingSourceIds'])
        count=int(audit['witnessRows'])
    else:
        witness=optional_areas._dual_rows(matrix,limits,targets,weights,30.)
        count=len(witness)
        if not 0<count<=4096:return [],count
        nodes=set(int(i)for i in matrix[witness].indices)
        identities={str(f['sourceId'])for f in features
                    if nodes.intersection(int(i)for i in feature_nodes[f['id']])}
        audit.update(certificateMethod='exact-road-physical-subsystem',witnessRows=count,
                     conflictingSourceIds=sorted(identities))
    roads=[f for f in features if f['category']=='road'and str(f['sourceId'])in identities]
    selected=sorted({str(f['sourceId'])for f in roads})
    # Bound COMPLETE source ways, not only the clipped visible fragments.
    # Avoid double-counting one source represented by multiple core fragments.
    by_source={}
    for f in roads:
        xy=np.asarray(f['originalXY'],dtype=float)
        if len(xy)<2 or not np.isfinite(xy).all():return [],count
        if len(f.get('originalNodeIds',()))!=len(xy):return [],count
        by_source.setdefault(str(f['sourceId']),[]).append(xy)
    length=sum(max(LineString(xy).length for xy in parts)for parts in by_source.values())
    xy=np.concatenate([p for parts in by_source.values()for p in parts])if roads else np.empty((0,2))
    if (not selected or len(selected)>MAX_WAYS or length>MAX_LENGTH_METRES or
            float(np.max(np.ptp(xy,axis=0)))>MAX_EXTENT_METRES):
        audit['roadClosureRefused']='Physical witness exceeds bounded complete-source closure limits'
        return [],count
    # An exact witness identifies a conflict, not which real-world road is
    # wrong. Try one short connecting service way before closing main roads.
    # The pipeline must rebuild and physically validate every survivor; if
    # another conflict remains it produces its own bounded witness/retry.
    # Keep the complete witness bounds above even when trying a smaller cut.
    audit.update(witnessRoadLengthMetres=float(length),witnessRoadSourceCount=len(selected))
    policy='complete-bounded-witness'
    if any(f.get('tags',{}).get('highway')!='service'for f in roads):
        candidates=[]
        for identity,parts in by_source.items():
            fragments=[f for f in roads if str(f['sourceId'])==identity]
            if not all(f.get('tags',{}).get('highway')=='service'for f in fragments):continue
            source_length=max(LineString(part).length for part in parts)
            if source_length>MAX_SERVICE_CONNECTOR_METRES:continue
            other_nodes={str(node)for f in roads if str(f['sourceId'])!=identity
                         for node in f['originalNodeIds']}
            if not all(str(f['originalNodeIds'][0])in other_nodes and
                       str(f['originalNodeIds'][-1])in other_nodes for f in fragments):continue
            candidates.append((source_length,identity))
        if candidates:
            length,identity=min(candidates)
            selected=[identity];xy=np.concatenate(by_source[identity])
            policy='short-service-connector-first'
    audit.update(selectedComponentKinds={identity:'unresolved-road'for identity in selected},
        selectedLengthMetres=float(length),selectedSourceCount=len(selected),
        selectedBoundsMetres=[float(xy[:,0].min()),float(xy[:,1].min()),float(xy[:,0].max()),float(xy[:,1].max())],
        roadClosureRecipe=RECIPE,selectionPolicy=policy,
        availabilityMeaning='Temporarily unavailable in the game; real-world road condition unknown')
    return selected,count
