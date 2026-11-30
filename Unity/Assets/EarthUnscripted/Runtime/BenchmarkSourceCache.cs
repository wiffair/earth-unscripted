using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
namespace EarthUnscripted
{
    // A generation-cold benchmark retains fixed downloaded inputs, but gets its
    // own writable copy. Neither the owner cache nor prepared meshes are deleted.
    public static class BenchmarkSourceCache
    {
        static readonly string[] Folders={"Raw","OpenStreetMap","FarTerrain","WorldDataReceipts"};
        [DllImport("/usr/lib/libSystem.B.dylib",EntryPoint="clonefile",SetLastError=true)]
        static extern int CloneFile(string source,string target,int flags);
        public sealed class Result {public long bytes;public int files;public string[] folders;}
        public static Task<Result> CopyAsync(string source,string target,bool mac,CancellationToken cancellation)=>Task.Run(()=>Copy(source,target,mac,cancellation),cancellation);
        public static Result Copy(string source,string target,bool mac,CancellationToken cancellation)
        {
            var result=new Result();var included=new List<string>();byte[] buffer=null;
            foreach(string folder in Folders)
            {
                cancellation.ThrowIfCancellationRequested();var input=Path.Combine(source,folder);if(!Directory.Exists(input)||Link(input))continue;
                bool copied=false;var pending=new Stack<(string,string)>();pending.Push((input,Path.Combine(target,folder)));
                while(pending.Count>0)
                {
                    var pair=pending.Pop();cancellation.ThrowIfCancellationRequested();Directory.CreateDirectory(pair.Item2);
                    foreach(string directory in Directory.EnumerateDirectories(pair.Item1))if(!Link(directory))pending.Push((directory,Path.Combine(pair.Item2,Path.GetFileName(directory))));
                    foreach(string file in Directory.EnumerateFiles(pair.Item1))
                    {
                        cancellation.ThrowIfCancellationRequested();string name=Path.GetFileName(file);
                        if(Link(file)||name.Contains(".partial")||name.EndsWith(".lock",StringComparison.Ordinal)||name.EndsWith(".resume.json",StringComparison.Ordinal))continue;
                        string output=Path.Combine(pair.Item2,name);long bytes;
                        try
                        {
                            var before=new FileInfo(file);bytes=before.Length;long stamp=before.LastWriteTimeUtc.Ticks;
                            bool cloned=false;if(mac)try{cloned=CloneFile(file,output,0)==0;}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
                            if(!cloned)
                            {
                                var drive=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(output)));
                                if(drive.AvailableFreeSpace<bytes+512L*1024*1024)throw new IOException("Insufficient free disk space for an isolated source-cache copy");
                                using(var read=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                                using(var write=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                                {buffer??=new byte[128*1024];int count;while((count=read.Read(buffer,0,buffer.Length))>0){cancellation.ThrowIfCancellationRequested();write.Write(buffer,0,count);}}
                            }
                            var after=new FileInfo(file);
                            if(!after.Exists||after.Length!=bytes||after.LastWriteTimeUtc.Ticks!=stamp){File.Delete(output);continue;}
                        }
                        catch(FileNotFoundException){if(File.Exists(output))File.Delete(output);continue;}
                        catch(DirectoryNotFoundException){if(File.Exists(output))File.Delete(output);continue;}
                        result.bytes+=bytes;result.files++;copied=true;
                    }
                }
                if(copied)included.Add(folder);
            }
            result.folders=included.ToArray();return result;
        }
        static bool Link(string path)=>(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;
    }
}
