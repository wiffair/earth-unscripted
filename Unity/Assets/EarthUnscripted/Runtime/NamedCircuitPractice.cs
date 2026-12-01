using System;
namespace EarthUnscripted
{
    // Shared boot admission for explicit private named-driver circuit owners.
    // The existing isolated-product GUID, manifest/source pins and loan gates
    // remain mandatory in their callers; this chooses the boot path only.
    public static class NamedCircuitPractice
    {
        public static bool Requested=>HasOwnerFlag(Environment.GetCommandLineArgs());
        public static bool HasOwnerFlag(string[] arguments)=>Array.IndexOf(arguments,BertCircuitPractice.Flag)>=0||Array.IndexOf(arguments,FredCircuitPractice.Flag)>=0;
    }
}
