using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace DCL.Surgery
{
    // Offline spleen bed cache (user decision 2026-11-16): the pressed, volume-restored organ vertices are stored once in
    // Resources/SpleenBedCache.bytes under a SHA-256 key of every input the bed reads. A different key (other CT, fit, profile
    // values or patient spleen) falls back to the full computation, so the cache can make loading faster but never changes geometry.
    // Bump BedAlgorithm whenever BedOrgansUnderRisenSpleen or RestorePressedVolume changes, then regenerate:
    //   player -batchmode -nographics -surgeryWriteSpleenBedCache <file>   (always computes, writes, quits)
    // and copy <file> to Assets/Resources/SpleenBedCache.bytes (with -surgeryPatientPharaoh: SpleenBedCachePharaoh.bytes). Writing again from a build that holds the cache and comparing the
    // bytes checks that the cache equals a fresh computation.
    public sealed partial class SurgeryWorld
    {
        const string BedAlgorithm="spleen-bed-column-press+volume-restore.2";const string BedCacheMagic="DCLBED1";
        static readonly (string id,string unit)[] BedProfileInputs={("spleen.presentation_clearance","m"),("spleen.scale.y","m"),("spleen.thickness","m"),("spleen.bed_bank_slope","ratio"),("layer.depth_step","m"),("finish.maximum_displacement","m"),("needle.float_tolerance","m"),("explore.organ_contact_max_displacement","m")};
        public bool SpleenBedCacheHit{get;private set;}
        // One cache resource per patient fit (issue #178): the Pharaoh CT fit uses SpleenBedCachePharaoh.bytes. The bed runs before the patient is installed, so the profile fit decides.
        string SpleenBedResource=>profile.PharaohFit?"SpleenBedCachePharaoh":"SpleenBedCache";
        static string BedCacheWritePath{get{var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryWriteSpleenBedCache");return at>=0&&at+1<args.Length?args[at+1]:null;}}
        static bool BedCacheDisabled=>BedCacheWritePath!=null||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoSpleenBedCache")>=0;

        // Start-up (opt1, 2026-12-23): the same byte stream the BinaryWriter key below wrote (7-bit length + UTF-8 strings, little-endian
        // floats and ints, the vertex and index arrays as their raw bytes) is hashed in place instead of being copied value by value into a
        // MemoryStream first, so the key and the cached file stay byte-identical. -surgerySelfTest also computes the former key and compares.
        byte[] SpleenBedKey(Vector3 centre,Mesh spleenRest)
        {
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            void Raw<T>(ReadOnlySpan<T> a)where T:unmanaged=>hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a));
            void Float(float v)=>Raw<float>(stackalloc float[]{v});
            void Text(string s){var bytes=System.Text.Encoding.UTF8.GetBytes(s);Span<byte> length=stackalloc byte[5];int k=0;for(uint n=(uint)bytes.Length;;n>>=7){length[k++]=(byte)(n>=0x80?n&0x7F|0x80:n);if(n<0x80)break;}Raw<byte>(length.Slice(0,k));Raw<byte>(bytes);}
            void V3(Vector3 v)=>Raw<Vector3>(stackalloc Vector3[]{v});
            Text(BedAlgorithm);foreach(var (id,unit) in BedProfileInputs){Text(id);Float(F(id,unit));}
            V3(centre);V3(spleenRestBounds.min);V3(spleenRestBounds.max);Raw<Vector3>(spleenRest.vertices);Raw<Vector3>(spleenRest.normals);
            foreach(var id in referenceOrgans.Keys)
            {
                if(id=="candidate50")continue;Text(id);var m=referenceOrgans[id].transform.localToWorldMatrix;for(int i=0;i<16;i++)Float(m[i]);
                foreach(var mesh in new[]{originalMeshes[id],smoothMeshes[id]}){Raw<Vector3>(mesh.vertices);Raw<int>(mesh.triangles);}
            }
            var key=hash.GetHashAndReset();
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySelfTest")>=0)
            {
                var former=FormerSpleenBedKey(centre,spleenRest);bool same=former.AsSpan().SequenceEqual(key);
                Debug.Log("DCL_SPLEEN_BED_KEY_SELF_TEST "+(same?"PASS":"FAIL")+" key="+BitConverter.ToString(key).Replace("-","")+" former="+BitConverter.ToString(former).Replace("-",""));
                if(!same)throw new InvalidOperationException("Spleen bed key differs from the former BinaryWriter key");
            }
            return key;
        }
        // The former key (BinaryWriter into a MemoryStream), kept only as the self-test reference for SpleenBedKey.
        byte[] FormerSpleenBedKey(Vector3 centre,Mesh spleenRest)
        {
            using var buffer=new MemoryStream();using var w=new BinaryWriter(buffer);
            void V3(Vector3 v){w.Write(v.x);w.Write(v.y);w.Write(v.z);}
            w.Write(BedAlgorithm);foreach(var (id,unit) in BedProfileInputs){w.Write(id);w.Write(F(id,unit));}
            V3(centre);V3(spleenRestBounds.min);V3(spleenRestBounds.max);foreach(var v in spleenRest.vertices)V3(v);foreach(var n in spleenRest.normals)V3(n);
            foreach(var id in referenceOrgans.Keys)
            {
                if(id=="candidate50")continue;w.Write(id);var m=referenceOrgans[id].transform.localToWorldMatrix;for(int i=0;i<16;i++)w.Write(m[i]);
                foreach(var mesh in new[]{originalMeshes[id],smoothMeshes[id]}){foreach(var v in mesh.vertices)V3(v);foreach(int t in mesh.triangles)w.Write(t);}
            }
            w.Flush();using var sha=SHA256.Create();return sha.ComputeHash(buffer.GetBuffer(),0,(int)buffer.Length);
        }

        // Returns the cached vertices per (organ, smooth) when the stored key matches and every vertex count fits; otherwise null.
        Dictionary<(string id,bool smooth),Vector3[]> LoadSpleenBedCache(byte[] key)
        {
            var asset=Resources.Load<TextAsset>(SpleenBedResource);if(asset==null){Debug.Log("DCL_SPLEEN_BED_CACHE MISS reason=absent");return null;}
            try
            {
                using var r=new BinaryReader(new MemoryStream(asset.bytes));
                if(r.ReadString()!=BedCacheMagic){Debug.LogWarning("DCL_SPLEEN_BED_CACHE MISS reason=format");return null;}
                var stored=r.ReadBytes(key.Length);for(int i=0;i<key.Length;i++)if(stored[i]!=key[i]){Debug.Log("DCL_SPLEEN_BED_CACHE MISS reason=key");return null;}
                int count=r.ReadInt32();var entries=new Dictionary<(string,bool),Vector3[]>();
                for(int e=0;e<count;e++)
                {
                    string id=r.ReadString();bool smooth=r.ReadBoolean();int n=r.ReadInt32();
                    if(!referenceOrgans.ContainsKey(id)||(smooth?smoothMeshes[id]:originalMeshes[id]).vertexCount!=n){Debug.LogWarning("DCL_SPLEEN_BED_CACHE MISS reason=shape organ="+id);return null;}
                    var v=new Vector3[n];StartupCache.ReadInto(r,v);entries.Add((id,smooth),v);
                }
                return entries;
            }
            catch(EndOfStreamException){Debug.LogWarning("DCL_SPLEEN_BED_CACHE MISS reason=truncated");return null;}
        }

        void WriteSpleenBedCache(string path,byte[] key,List<(string id,bool smooth,Vector3[] vertices)> entries)
        {
            using(var w=new BinaryWriter(File.Create(path)))
            {
                w.Write(BedCacheMagic);w.Write(key);w.Write(entries.Count);
                foreach(var (id,smooth,vertices) in entries){w.Write(id);w.Write(smooth);w.Write(vertices.Length);foreach(var v in vertices){w.Write(v.x);w.Write(v.y);w.Write(v.z);}}
            }
            Debug.Log("DCL_SPLEEN_BED_CACHE WRITTEN path="+path+" entries="+entries.Count);
        }
    }
}
