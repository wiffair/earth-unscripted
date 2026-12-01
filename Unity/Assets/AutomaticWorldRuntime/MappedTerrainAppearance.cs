using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        [Serializable] public sealed class LandCoverPatch
        {
            public string recipe,year,attribution,quality,sourceSHA256,sourceURL;
            public float minX,minZ,step;public int nx,nz,nativeResolutionMetres;public int[] values;
        }
        LandCoverPatch landCoverPatch;int landCoverRevision;
        Material bareGround,permanentSnow;Texture2D bareTexture,snowTexture;
        public string GroundAppearanceSource=>landCoverPatch?.attribution??"Land cover unavailable; default ground appearance";
        internal static bool ValidLandCover(LandCoverPatch p)
        {
            if(p==null||p.recipe!="gibs-igbp-2024-nearest-v1"||p.year!="2024-01-01"||p.nx!=65||p.nz!=65||p.step!=512||p.values?.Length!=4225||p.nativeResolutionMetres!=500||
                float.IsNaN(p.minX)||float.IsInfinity(p.minX)||float.IsNaN(p.minZ)||float.IsInfinity(p.minZ)||p.sourceSHA256?.Length!=64)return false;
            foreach(int value in p.values)if(value!=255&&(value<1||value>17))return false;
            return true;
        }
        internal static int LandCoverAt(LandCoverPatch p,float x,float z)
        {
            if(p==null||!float.IsFinite(x)||!float.IsFinite(z))return 255;
            float gx=(x-p.minX)/p.step,gz=(z-p.minZ)/p.step;
            if(gx<0||gz<0||gx>p.nx-1||gz>p.nz-1)return 255;
            return p.values[Mathf.RoundToInt(gz)*p.nx+Mathf.RoundToInt(gx)];
        }
        internal static int GroundMaterialClass(int code)=>code==15?15:code==16?16:code==6||code==7?code:0;
        static Texture2D GroundTexture(bool snow)
        {
            const int n=128;var texture=new Texture2D(n,n,TextureFormat.RGB24,true){name=snow?"Permanent snow fine surface":"Approximate bare ground fine surface",wrapMode=TextureWrapMode.Repeat};
            var pixels=new Color[n*n];uint state=129821;
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
            {state=1664525*state+1013904223;float grain=(state&65535)/65535f;float ripple=Mathf.Sin(z*Mathf.PI*2*8/n+Mathf.Sin(x*Mathf.PI*2/n)*.8f);pixels[z*n+x]=(snow?new Color(.90f,.94f,.98f):new Color(.72f,.62f,.43f))*(snow?.96f+grain*.04f:.91f+grain*.08f+ripple*.018f);}
            texture.SetPixels(pixels);texture.Apply(true);return texture;
        }
        void EnsureMappedGroundMaterials()
        {
            if(bareGround)return;
            bareGround=Material("Approximate barren ground · soil/sand/rock",Color.white);permanentSnow=Material("Mapped permanent snow and ice",Color.white);
            bareTexture=GroundTexture(false);snowTexture=GroundTexture(true);
            foreach(var pair in new[]{(bareGround,bareTexture),(permanentSnow,snowTexture)})
            {pair.Item1.SetTexture("_BaseMap",pair.Item2);pair.Item1.SetFloat("_Smoothness",.04f);}
        }
        void ApplyMappedGroundStyle(Shader shader)
        {
            EnsureMappedGroundMaterials();
            foreach(var pair in new[]{(bareGround,bareTexture),(permanentSnow,snowTexture)})
            {EarthUnscripted.GameGraphics.SetShader(pair.Item1,shader);pair.Item1.SetColor("_BaseColor",Color.white);pair.Item1.SetTexture("_BaseMap",pair.Item2);pair.Item1.SetVector("_TileSize",new Vector4(2,2,0,0));pair.Item1.SetFloat("_NormalStrength",0);pair.Item1.SetFloat("_Smoothness",.04f);}
            ApplyDryGroundStyle(shader);
        }
        Material GroundMaterial(int code)
        {if(code==15){EnsureMappedGroundMaterials();return permanentSnow;}if(IsDryMaterial(code))return DryGroundMaterial(code);return grass;}
        Material TerrainMaterialAt(float x,float z)=>GroundMaterial(ApproximateGroundClassAt(x,z));
        // Appearance authority only: callers must not infer grip or snow depth.
        public int GroundAppearanceClassAt(Vector3 point)=>ApproximateGroundClassAt(point.x,point.z);
        IEnumerator FetchLandCover(float seconds,Func<bool> cancelled=null)
        {
            using(var request=Post("/landcover",ObserverRequest()))
            {
                request.timeout=Mathf.Max(1,Mathf.CeilToInt(seconds));var operation=request.SendWebRequest();double end=Time.realtimeSinceStartupAsDouble+seconds;
                while(!operation.isDone){if(cancelled?.Invoke()==true){request.Abort();throw new OperationCanceledException();}if(Time.realtimeSinceStartupAsDouble>end){request.Abort();yield break;}yield return null;}
                if(request.result!=UnityWebRequest.Result.Success)yield break;
                LandCoverPatch patch=null;try{patch=JsonUtility.FromJson<LandCoverPatch>(request.downloadHandler.text);}catch(ArgumentException){}
                if(!ValidLandCover(patch))yield break;
                landCoverPatch=patch;landCoverRevision++;
                // Rebind appearance only. Heights, published meshes, collision support
                // and weather/tyre coefficients retain their independent authorities.
                foreach(var pair in chunks)
                    foreach(var renderer in pair.Value.GetComponentsInChildren<MeshRenderer>(true))
                        if(renderer.name=="Terrain")renderer.sharedMaterial=TerrainMaterialAt((pair.Key.x+.5f)*ChunkSize,(pair.Key.y+.5f)*ChunkSize);
            }
        }
        IEnumerator LandCoverLoop()
        {
            while(embedded)
            {
                if(landCoverPatch==null||observer.x<landCoverPatch.minX+8192||observer.z<landCoverPatch.minZ+8192||observer.x>landCoverPatch.minX+24576||observer.z>landCoverPatch.minZ+24576)
                    yield return FetchLandCover(10);
                yield return new WaitForSecondsRealtime(15);
            }
        }
        void DisposeMappedGround()
        {DisposeDryGround();foreach(var value in new UnityEngine.Object[]{bareGround,permanentSnow,bareTexture,snowTexture})if(value)Destroy(value);}
    }
}
