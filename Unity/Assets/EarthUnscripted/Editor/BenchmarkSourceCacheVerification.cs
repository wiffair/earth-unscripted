using System;
using System.IO;
using System.Threading;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class BenchmarkSourceCacheVerification
    {
        public static void Run()
        {
            string root=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBenchmarkSources-"+Guid.NewGuid().ToString("N"));
            try
            {
                string owner=Path.Combine(root,"owner"),copy=Path.Combine(root,"copy");Directory.CreateDirectory(copy);
                foreach(string folder in new[]{"Raw/nested","OpenStreetMap","FarTerrain","WorldDataReceipts","Prepared","FinishedGeometry"})Directory.CreateDirectory(Path.Combine(owner,folder));
                File.WriteAllText(Path.Combine(owner,"Raw/nested/height.tif"),"immutable source bytes");
                File.WriteAllText(Path.Combine(owner,"OpenStreetMap/map.pbf"),"map bytes");
                File.WriteAllText(Path.Combine(owner,"Raw/height.partial"),"unfinished");File.WriteAllText(Path.Combine(owner,"OpenStreetMap/map.lock"),"lease");
                File.WriteAllText(Path.Combine(owner,"Prepared/roads.json"),"prepared");File.WriteAllText(Path.Combine(owner,"FinishedGeometry/road.eugeo"),"mesh");
                var result=BenchmarkSourceCache.Copy(owner,copy,false,CancellationToken.None);
                if(result.files!=2||result.bytes!=31||result.folders.Length!=2)throw new Exception("Wrong retained source inventory");
                if(File.ReadAllText(Path.Combine(copy,"Raw/nested/height.tif"))!="immutable source bytes"||File.ReadAllText(Path.Combine(copy,"OpenStreetMap/map.pbf"))!="map bytes")throw new Exception("Source bytes changed");
                if(Directory.Exists(Path.Combine(copy,"Prepared"))||Directory.Exists(Path.Combine(copy,"FinishedGeometry"))||File.Exists(Path.Combine(copy,"Raw/height.partial"))||File.Exists(Path.Combine(copy,"OpenStreetMap/map.lock")))throw new Exception("Non-source or unfinished files escaped into generation-cold cache");
                File.WriteAllText(Path.Combine(copy,"OpenStreetMap/map.pbf"),"test mutation");if(File.ReadAllText(Path.Combine(owner,"OpenStreetMap/map.pbf"))!="map bytes")throw new Exception("Copy aliases owner data");
                var cancellation=new CancellationTokenSource();cancellation.Cancel();bool cancelled=false;try{BenchmarkSourceCache.Copy(owner,Path.Combine(root,"cancelled"),false,cancellation.Token);}catch(OperationCanceledException){cancelled=true;}cancellation.Dispose();
                if(!cancelled)throw new Exception("Source preparation cannot be cancelled");
                Debug.Log("BENCHMARK_SOURCE_CACHE_PASS source-only inventory, exact bytes, owner isolation, unfinished-file exclusion and cancellation");
            }
            finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        }
    }
}
