Staged new verification only. Overlay Editor files into Unity/Assets/EarthUnscripted/Editor.
Requires root's new TrafficCar.JunctionSharedArmOwner(GeoRoad,Vector3) helper.
Run EarthUnscripted.Editor.TrafficJunctionArmOwnershipVerification.Batch.

Reuses private TrafficCooperationVerification.World via reflection, with three
real producer-mesh roads. Exact attempt38 probe/body and a mirrored RHT fixture.
The actual JunctionSupportPoint guard is checked with explicit global third-arm
projection and actual owned static asphalt prerequisites for all geometry/metadata
negatives. Covers unconnected node, wrong layer, bridge, tunnel, displaced node,
third-only ribbon, disabled real asphalt and nearer Footpaths collider; positives
are restored between changes. Tests source/target cross-section overlap corner
against actual asphalt when present, otherwise reports its helper-only scope.
Eight-metre and source-height exclusions are explicitly helper contract assertions.
No Unity/build execution was performed by this staging agent; root integrates/runs.
No existing files changed and no canonical source writes.
