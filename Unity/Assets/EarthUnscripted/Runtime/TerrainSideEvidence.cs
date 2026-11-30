using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // Observer only: ordinary BetaSmoke remains the sole driver. Functional QA
    // PNG readback/queries are explicit overhead, never performance evidence.
    public sealed class TerrainSideEvidence : MonoBehaviour
    {
        TerrainSideEvidenceAdmission.Config config;GameSession session;
        string output,failure;float sampledDistance;Vector3 sampledPosition;bool sampled;
        readonly HashSet<string> completed=new HashSet<string>();readonly List<string> written=new List<string>();
        public static TerrainSideEvidence BindIfRequested(BetaSmokeVerification owner,GameSession session)
        {
            if(!TerrainSideEvidenceAdmission.Requested)return null;
            var c=TerrainSideEvidenceAdmission.Load(Environment.GetCommandLineArgs(),SinglePlayerBeta.Enabled,SinglePlayerBeta.OwnsSession,SinglePlayerBeta.VerificationOutput,SinglePlayerBeta.DataRoot,SinglePlayerBeta.WorldCacheRoot);
            var observer=owner.gameObject.AddComponent<TerrainSideEvidence>();observer.config=c;observer.session=session;observer.output=SinglePlayerBeta.VerificationOutput;
            session.View.Mode=2; // Existing normal camera mode; no eye/pose override.
            observer.StartCoroutine(observer.Watch());return observer;
        }
        public void ObservePhysicalDistance(float metres)
        {sampledDistance=metres;sampledPosition=session.Car.Body.position;sampled=true;}
        IEnumerator Watch()
        {
            for(;;)
            {
                yield return new WaitForEndOfFrame();
                if(failure!=null||completed.Count==config.captures.Length)yield break;
                if(!sampled)continue;
                // Include physical motion since the driver's latest sample.
                float actual=sampledDistance+Vector3.Distance(sampledPosition,session.Car.Body.position);
                foreach(var capture in config.captures)
                {
                    if(completed.Contains(capture.id)||actual<capture.metres)continue;
                    if(actual>capture.metres+capture.toleranceMetres){failure="missed distance window: "+capture.id;yield break;}
                    if(Vector3.Distance(session.Car.Body.position,V(capture.near))>capture.nearMetres)continue;
                    try{Capture(capture,actual);completed.Add(capture.id);}
                    catch(Exception error){failure=capture.id+": "+error.GetType().Name+": "+error.Message;}
                    if(failure!=null)yield break;
                }
            }
        }
        static Vector3 V(float[] v)=>new Vector3(v[0],v[1],v[2]);
        static JArray XYZ(Vector3 v)=>new JArray((double)v.x,(double)v.y,(double)v.z);
        static JArray Q(Quaternion q)=>new JArray((double)q.x,(double)q.y,(double)q.z,(double)q.w);
        static string Hash(byte[] b){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
        void Write(string name,byte[] bytes)
        {
            TerrainSideEvidenceAdmission.CheckOwned(output);
            string path=Path.Combine(output,name);if(File.Exists(path)||Directory.Exists(path))throw new IOException("Evidence target exists");
            using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(bytes,0,bytes.Length);
            written.Add(name);
        }
        static JObject MeshIdentity(Mesh m)=>m?new JObject{["entityId"]=m.GetEntityId().ToString(),["name"]=m.name,["vertices"]=m.vertexCount,["submeshes"]=m.subMeshCount,["boundsCenter"]=XYZ(m.bounds.center),["boundsSize"]=XYZ(m.bounds.size)}:null;
        static string ObjectPath(Transform t)
        {string p=t.name;for(int depth=0;t.parent&&depth<16;depth++){t=t.parent;p=t.name+"/"+p;}return p;}
        static JObject ColliderIdentity(Collider c)
        {
            if(!c)return null;var mc=c as MeshCollider;var filter=c.GetComponent<MeshFilter>();var renderer=c.GetComponent<MeshRenderer>();
            return new JObject{["name"]=c.name,["path"]=ObjectPath(c.transform),["entityId"]=c.GetEntityId().ToString(),["type"]=c.GetType().Name,["enabled"]=c.enabled,["active"]=c.gameObject.activeInHierarchy,["isTrigger"]=c.isTrigger,["layer"]=c.gameObject.layer,["boundsCenter"]=XYZ(c.bounds.center),["boundsSize"]=XYZ(c.bounds.size),["convex"]=mc?(JToken)new JValue(mc.convex):null,["colliderMesh"]=mc?MeshIdentity(mc.sharedMesh):null,["renderMesh"]=filter?MeshIdentity(filter.sharedMesh):null,["sameRenderColliderMesh"]=mc&&filter&&mc.sharedMesh==filter.sharedMesh,["rendererEnabled"]=renderer&&renderer.enabled};
        }
        JObject Probe(TerrainSideEvidenceAdmission.Probe p)
        {
            Vector3 origin=V(p.origin),direction=V(p.direction).normalized;RaycastHit hit;bool overlap=false;
            bool found;
            if(p.kind=="capsule")
            {overlap=Physics.CheckCapsule(origin,V(p.end),p.radius,~(1<<8),QueryTriggerInteraction.Ignore);found=Physics.CapsuleCast(origin,V(p.end),p.radius,direction,out hit,p.distance,~(1<<8),QueryTriggerInteraction.Ignore);}
            else found=Physics.Raycast(origin,direction,out hit,p.distance,~(1<<8),QueryTriggerInteraction.Ignore);
            bool any=found||overlap;
            // Expected metadata is root-authored, not reconstructed from mesh.
            string verdict=p.expectation=="pending"?"pending-metadata":((p.expectation=="hit")==any&&(p.colliderName==null||found&&hit.collider.name==p.colliderName)?"observed-match":"observed-mismatch");
            return new JObject{["id"]=p.id,["kind"]=p.kind,["origin"]=XYZ(origin),["directionNormalized"]=XYZ(direction),["distanceLimit"]=p.distance,["capsuleEnd"]=p.end==null?null:XYZ(V(p.end)),["radius"]=p.radius,["layerMask"]=~(1<<8),["triggerPolicy"]="Ignore",["startingCapsuleOverlaps"]=overlap,["hit"]=found,["hitDistance"]=found?(JToken)new JValue((double)hit.distance):null,["point"]=found?XYZ(hit.point):null,["normal"]=found?XYZ(hit.normal):null,["collider"]=found?ColliderIdentity(hit.collider):null,["triangleIndex"]=found&&p.kind!="capsule"&&hit.collider is MeshCollider&&hit.triangleIndex>=0?(JToken)new JValue(hit.triangleIndex):null,["triangleIndexAuthority"]="only actual Physics.Raycast hit; capsule never supplies triangle provenance",["expectation"]=p.expectation,["authority"]=p.authority,["expectedColliderName"]=p.colliderName,["diagnosticVerdict"]=verdict,["acceptance"]="pending-root-review"};
        }
        // Pure guard: no camera/vehicle/viewport mutation; caller fails the requested capture.
        public static bool NormalPresentation(bool cameraActive,bool viewActive,int mode,bool eyeOverride,bool preview,bool lookBack,bool targetTexture,Vector3 position,Vector3 expectedEye,Rect pixels,int width,int height)
        {
            return cameraActive&&viewActive&&mode==2&&!eyeOverride&&!preview&&!lookBack&&!targetTexture&&
                Vector3.Distance(position,expectedEye)<.001f&&width>0&&height>0&&
                Mathf.Abs(pixels.x)<.5f&&Mathf.Abs(pixels.y)<.5f&&Mathf.Abs(pixels.width-width)<.5f&&Mathf.Abs(pixels.height-height)<.5f;
        }
        void Capture(TerrainSideEvidenceAdmission.Capture request,float actualDistance)
        {
            var view=session.View;var camera=view.GetComponent<Camera>();
            if(!camera||!NormalPresentation(camera.isActiveAndEnabled&&camera.targetDisplay==0,view.isActiveAndEnabled,view.Mode,view.DevelopmentCockpitEye.HasValue,view.Preview,session.Input.LookBack,camera.targetTexture,camera.transform.position,session.Car.transform.TransformPoint(session.Car.Visual.CockpitEye),camera.pixelRect,Screen.width,Screen.height))throw new IOException("normal full-screen cockpit camera unavailable");
            if(!Screen.fullScreen||Screen.width<1||Screen.height<1||(long)Screen.width*Screen.height>16777216)throw new IOException("fullscreen capture dimensions refused");
            var chunks=new JArray();
            foreach(var key in config.chunks)
            {
                var root=session.World.AutomaticWorld.Renderer.transform.Find("Generated chunk "+new Vector2Int(key.x,key.z));
                var terrain=root?root.Find("Terrain"):null;var collider=terrain?terrain.GetComponent<MeshCollider>():null;var filter=terrain?terrain.GetComponent<MeshFilter>():null;var renderer=terrain?terrain.GetComponent<MeshRenderer>():null;
                chunks.Add(new JObject{["x"]=key.x,["z"]=key.z,["rootFound"]=root!=null,["rootActive"]=root&&root.gameObject.activeInHierarchy,["terrainFound"]=terrain!=null,["collider"]=ColliderIdentity(collider),["renderMesh"]=filter?MeshIdentity(filter.sharedMesh):null,["rendererEnabled"]=renderer&&renderer.enabled,["metadataStatus"]=root&&collider&&filter&&renderer?"observed-instance-identities-only":"pending-missing-chunk-component",["provenance"]="not inferred from finished meshes"});
            }
            var probes=new JArray();foreach(var p in request.probes)probes.Add(Probe(p));
            var car=session.Car;var support=new JArray();for(int i=0;i<4;i++)support.Add(new JObject{["wheel"]=i,["grounded"]=car.WheelGrounded[i],["surface"]=car.ContactSurfaceNames[i],["point"]=XYZ(car.ContactPoints[i]),["normal"]=XYZ(car.ContactNormals[i])});
            var road=session.CurrentRoad;
            var snapshot=new JObject{["schema"]=1,["kind"]="terrain-side-native-diagnostic",["nonce"]=config.nonce,["id"]=request.id,["unityFrame"]=Time.frameCount,["realtime"]=Time.realtimeSinceStartupAsDouble,["fixedTime"]=Time.fixedTimeAsDouble,["phase"]="WaitForEndOfFrame normal display readback",["requestedPhysicalMetres"]=request.metres,["physicalMetresAtEOF"]=actualDistance,["toleranceMetres"]=request.toleranceMetres,["requestedNear"]=XYZ(V(request.near)),["nearMetres"]=request.nearMetres,["bodyPosition"]=XYZ(car.Body.position),["bodyRotation"]=Q(car.Body.rotation),["velocity"]=XYZ(car.Body.linearVelocity),["angularVelocity"]=XYZ(car.Body.angularVelocity),["grounded"]=car.Grounded,["support"]=support,["input"]=new JObject{["enabled"]=session.Input.enabled,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["steer"]=session.Input.Steer,["lookBack"]=session.Input.LookBack},["actualRoad"]=road==null?null:new JObject{["id"]=road.id,["sourceWay"]=road.NativeSourceWay,["layer"]=road.layer,["levelStatus"]="GeoRoad carries layer only; exact source level pending producer tape",["bridge"]=road.bridge,["tunnel"]=road.tunnel},["camera"]=new JObject{["mode"]=view.Mode,["modeName"]=view.ModeName,["normalCockpitEye"]=XYZ(car.Visual.CockpitEye),["position"]=XYZ(camera.transform.position),["rotation"]=Q(camera.transform.rotation),["fieldOfView"]=camera.fieldOfView,["pixelRect"]=new JArray(camera.pixelRect.x,camera.pixelRect.y,camera.pixelRect.width,camera.pixelRect.height),["cullingMask"]=camera.cullingMask,["fullScreen"]=Screen.fullScreen,["fullScreenMode"]=Screen.fullScreenMode.ToString(),["width"]=Screen.width,["height"]=Screen.height},["chunks"]=chunks,["probes"]=probes,["acceptance"]="pending-root-review",["performanceScope"]="explicit functional QA overhead; no performance claim"};
            Texture2D texture=null;byte[] png;
            try{texture=ScreenCapture.CaptureScreenshotAsTexture();if(!texture||texture.width!=Screen.width||texture.height!=Screen.height)throw new IOException("fullscreen PNG dimensions mismatch");png=texture.EncodeToPNG();}
            finally{if(texture)Destroy(texture);}
            if(png==null||png.Length<64||png.Length>33554432)throw new IOException("PNG byte cap");
            string pngName="terrain-side-"+request.id+".png";snapshot["pngFile"]=pngName;snapshot["pngSha256"]=Hash(png);snapshot["pngBytes"]=png.Length;
            Write(pngName,png);byte[] json=System.Text.Encoding.UTF8.GetBytes(snapshot.ToString());if(json.Length>262144)throw new IOException("snapshot byte cap");Write("terrain-side-"+request.id+".json",json);
        }
        public void RequireComplete()
        {
            if(failure!=null)throw new IOException(failure);
            if(completed.Count!=config.captures.Length||written.Count!=config.captures.Length*2)throw new IOException("requested EOF captures/probes/writer files missing");
            foreach(var name in written){TerrainSideEvidenceAdmission.CheckOwned(Path.Combine(output,name));if(new FileInfo(Path.Combine(output,name)).Length<=0)throw new IOException("empty evidence file");}
        }
    }
}
