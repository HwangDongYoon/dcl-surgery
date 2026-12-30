using System;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace DCL.Surgery
{
    // File-original qualification only. No process-memory/loaded-byte hashing claim.
    public static class LoadedModuleAudit
    {
        [Serializable]
        public sealed class Evidence
        {
            public string phase, status="UNKNOWN", reason, loadedPath, loadedMvid, physicalPath, physicalMvid, physicalSha256;
            public long physicalBytes;
            public string meaning="Engine-reported loaded path/module ID compared with an explicitly named physical file; SHA is physical-file SHA, not loaded-memory SHA";
        }
        public static Evidence Capture(Assembly assembly, string loadedPath, string physicalPath)
        {
            var result=new Evidence { loadedPath=loadedPath, physicalPath=physicalPath };
            try {
                result.loadedMvid=assembly.ManifestModule.ModuleVersionId.ToString();
                if(string.IsNullOrWhiteSpace(loadedPath)||!Path.IsPathRooted(loadedPath))throw new InvalidDataException("Actual engine-loaded absolute path unavailable");
                if(string.IsNullOrWhiteSpace(physicalPath)||!Path.IsPathRooted(physicalPath))throw new InvalidDataException("Explicit physical original absolute path unavailable");
                result.loadedPath=Path.GetFullPath(loadedPath);result.physicalPath=Path.GetFullPath(physicalPath);
                byte[] raw=File.ReadAllBytes(result.physicalPath);result.physicalBytes=raw.LongLength;
                using(var sha=SHA256.Create())result.physicalSha256=BitConverter.ToString(sha.ComputeHash(raw)).Replace("-","").ToLowerInvariant();
                using(var stream=new MemoryStream(raw,false))using(var pe=new PEReader(stream)){
                    if(!pe.HasMetadata)throw new BadImageFormatException("Physical original has no managed metadata");
                    var metadata=pe.GetMetadataReader();result.physicalMvid=metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString();
                }
                bool equal=result.loadedPath==result.physicalPath && result.loadedMvid==result.physicalMvid && result.loadedMvid!=Guid.Empty.ToString();
                result.status=equal?"MATCH":"FAIL";result.reason=equal?null:"Loaded path/module ID differs from the explicit physical original";
            }
            catch(Exception e){result.status=e is BadImageFormatException?"FAIL":"UNKNOWN";result.reason=e.GetType().Name+": "+e.Message;}
            return result;
        }
        public static bool SameOriginal(Evidence first, Evidence final) => first!=null && final!=null && first.status=="MATCH" && final.status=="MATCH" &&
            first.loadedPath==final.loadedPath && first.loadedMvid==final.loadedMvid && first.physicalPath==final.physicalPath &&
            first.physicalMvid==final.physicalMvid && first.physicalSha256==final.physicalSha256 && first.physicalBytes==final.physicalBytes;
    }
}
