using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EarthUnscripted.NewbridgePrototype;
using UnityEngine;
using UnityEditor;

namespace EarthUnscripted.Editor
{
    // Drives the real startup iterator while substituting only network outcomes.
    // Does not enumerate acquisition/frontier/geometry children or wait in real time.
    public static class InitialSourceRetryVerification
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static FieldInfo Field(string name)=>typeof(NewbridgeWorld).GetField(name,Private)
            ??throw new Exception("Missing world field "+name);
        static void Check(bool value,string label)
        {if(!value)throw new Exception("INITIAL SOURCE RETRY FAIL "+label);}

        public static void Batch()
        {
            try{Run();EditorApplication.Exit(0);}
            catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
        }

        public static void Run()
        {
            Scenario(0,false,1,0); // Success is acquired once despite 24 duplicate points.
            Scenario(2,false,3,2); // Two transient failures recover within the budget.
            Scenario(3,true,3,2);  // A permanent failure never reaches frontier/readiness.
            Debug.Log("INITIAL SOURCE RETRY PASS: success, transient recovery, bounded failure");
        }

        static void Scenario(int failures,bool expectFailure,int expectedRequests,int expectedWaits)
        {
            var go=new GameObject("Initial source retry verification");go.SetActive(false);
            try
            {
                var world=go.AddComponent<NewbridgeWorld>();
                var first=new Vector3(219,0,-4);var second=new Vector3(-4,0,-4);
                // The 26th point must remain outside the original mandatory window.
                var points=Enumerable.Repeat(first,24).Concat(new[]{second,new Vector3(4000,0,-4)}).ToArray();
                Field("map").SetValue(world,new NewbridgeWorld.Map{routes=new[]{new NewbridgeWorld.DriveRoute{points=points}}});
                var areas=(IDictionary)Field("areas").GetValue(world);
                var bootstrapType=typeof(NewbridgeWorld).GetNestedType("Bootstrap",BindingFlags.NonPublic);
                var bootstrap=Activator.CreateInstance(bootstrapType,true);
                var routine=(IEnumerator)typeof(NewbridgeWorld).GetMethod("PrepareForwardCoverage",Private).Invoke(world,new[]{bootstrap});
                int firstRequests=0,secondRequests=0,waits=0,steps=0;bool frontier=false;Exception failure=null;
                try
                {
                    while(routine.MoveNext())
                    {
                        Check(++steps<20,"startup is bounded");
                        if(routine.Current is WaitForSecondsRealtime wait)
                        {
                            Check(wait.waitTime>=14&&wait.waitTime<=15.1f,"failure uses existing 15 second deadline");
                            Check(world.DataPreparationStage=="Waiting to retry required driving sources","backoff is not Ready");
                            waits++;continue;
                        }
                        var child=routine.Current as IEnumerator;
                        Check(child!=null,"expected child coroutine");
                        if(child.GetType().Name.Contains("<RefreshRoadFrontier>")) {frontier=true;break;}
                        Check(child.GetType().Name.Contains("<AcquireArea>"),"only source acquisition precedes frontier");
                        var requestField=child.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
                            .First(field=>field.FieldType.Name=="AreaRequest");
                        var request=requestField.GetValue(child);var requestType=request.GetType();
                        float x=(float)requestType.GetField("x").GetValue(request),z=(float)requestType.GetField("z").GetValue(request);
                        var key=new Vector2Int(Mathf.FloorToInt(x/1536),Mathf.FloorToInt(z/1536));
                        Check((bool)requestType.GetField("coverageOnly").GetValue(request),"coverage-only request retained");
                        Check(!(bool)requestType.GetField("cacheOnly").GetValue(request),"required source is resident");
                        if(key==new Vector2Int(0,-1))firstRequests++;
                        else {Check(key==new Vector2Int(-1,-1),"no 26th-point request");secondRequests++;}
                        if(key==new Vector2Int(0,-1)&&firstRequests<=failures)
                        {
                            Field("pendingArea").SetValue(world,key);Field("fetching").SetValue(world,true);
                            typeof(NewbridgeWorld).GetMethod("DataFailure",Private).Invoke(world,new object[]{"fixture source unavailable"});
                            Check(world.DataPreparationStage=="Waiting for area data","failed acquisition is not Ready");
                        }
                        else
                        {
                            areas[key]=new NewbridgeWorld.Map();
                            Field("recentDataFailure").SetValue(world,false);
                        }
                    }
                }
                catch(InvalidDataException error){failure=error;}
                finally{(routine as IDisposable)?.Dispose();}
                Check(firstRequests==expectedRequests&&waits==expectedWaits,"per-core request/wait budget");
                Check(!world.Ready,"verification never publishes readiness");
                Check(expectFailure==(failure!=null),"expected exhaustion result");
                if(expectFailure)
                {
                    Check(!frontier&&secondRequests==0,"missing mandatory core stops optional work");
                    Check(failure.Message.Contains("[0,-1]")&&failure.Message.Contains("after 3 attempts")&&failure.Message.Contains("fixture source unavailable"),"failure retains tile, budget and cause");
                    Check(!areas.Contains(new Vector2Int(0,-1)),"failure does not invent resident source");
                }
                else Check(frontier&&secondRequests==1,"duplicates skipped and next distinct core proceeds");
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
