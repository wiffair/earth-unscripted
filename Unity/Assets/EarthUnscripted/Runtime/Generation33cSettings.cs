using System;
namespace EarthUnscripted
{
    public static class Generation33cSettings
    {
        public const string ParallelOwnersFlag="-earthUnscriptedParallelJunctionOwners";
        public const string WorkerCountFlag="-earthUnscriptedJunctionOwnerWorkers";
        // Test override only; default and saved ON/OFF behavior remain unchanged.
        public static int ResolveWorkerCount(string[] arguments)
        {
            int index=Array.IndexOf(arguments,WorkerCountFlag);
            if(index<0)return 2;
            if(Array.LastIndexOf(arguments,WorkerCountFlag)!=index||index+1>=arguments.Length)
                throw new ArgumentException(WorkerCountFlag+" requires one of 2, 4 or 8");
            switch(arguments[index+1])
            {
                case "2":return 2;
                case "4":return 4;
                case "8":return 8;
                default:throw new ArgumentException("Unsupported fixed owner worker count: "+arguments[index+1]);
            }
        }
        public static bool ResolveParallelOwners(bool saved,string[] arguments)
        {
            int index=Array.IndexOf(arguments,ParallelOwnersFlag);
            if(index<0)return saved;
            if(Array.LastIndexOf(arguments,ParallelOwnersFlag)!=index||index+1>=arguments.Length)
                throw new ArgumentException(ParallelOwnersFlag+" requires one on/off value");
            switch(arguments[index+1].ToLowerInvariant())
            {
                case "on":return true;
                case "off":return false;
                default:throw new ArgumentException("Unknown 33c parallel owner choice: "+arguments[index+1]);
            }
        }
    }
}
