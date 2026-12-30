using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using UnityEngine;

namespace DCL.Surgery
{
    // Offline start-up cache (2026-12-13, start-up stage 2), the ClothDrape.Cache pattern for other pure start-up results: each result is
    // stored in Resources/<resource>.bytes under a SHA-256 key of every input (algorithm version, the solver settings read from the profile,
    // the source mesh vertices and indices). A key that is not in the file computes live, so the cache shortens loading but never changes a result.
    // Bump the caller's algorithm version whenever the cached computation changes, then regenerate with each patient (golden and Pharaoh):
    //   player -batchmode -nographics -surgerySelfTest [-surgeryPatientPharaoh] <writeFlag> <file>   (computes live, adds its entries to <file>)
    // and copy <file> to Assets/Resources/<resource>.bytes. Writing again from a build that holds the cache and comparing the bytes checks
    // that the cache equals a live computation.
    internal sealed class StartupCache
    {
        const string Magic="DCLSTART2";
        readonly string resource,label,writePath;Dictionary<string,byte[]> entries;
        internal StartupCache(string resource,string label,string writeFlag)
        {
            this.resource=resource;this.label=label;var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,writeFlag);writePath=at>=0&&at+1<args.Length?args[at+1]:null;
        }
        // The stored result for key, or null (absent, malformed or recording). A recording cache never answers from what it holds.
        internal byte[] Find(string key)
        {
            if(writePath!=null)return null;
            if(entries==null){var asset=Resources.Load<TextAsset>(resource);entries=asset!=null?Read(asset.bytes):null;if(entries==null){entries=new Dictionary<string,byte[]>();Debug.Log($"DCL_STARTUP_CACHE {label} MISS reason=absent");return null;}}
            if(entries.TryGetValue(key,out var packed))return Unpack(packed);
            Debug.Log($"DCL_STARTUP_CACHE {label} MISS reason=key");return null;
        }
        // Recording only: adds (or replaces) key in the write file, keeping the entries already there.
        internal void Store(string key,byte[] payload)
        {
            if(writePath==null)return;
            var all=File.Exists(writePath)?Read(File.ReadAllBytes(writePath)):new Dictionary<string,byte[]>();if(all==null)throw new InvalidDataException("Start-up cache file malformed: "+writePath);
            all[key]=Pack(payload);
            using(var w=new BinaryWriter(File.Create(writePath))){w.Write(Magic);w.Write(all.Count);foreach(var e in all){w.Write(e.Key);w.Write(e.Value.Length);w.Write(e.Value);}}
            Debug.Log($"DCL_STARTUP_CACHE {label} WRITTEN path={writePath} entries={all.Count}");
        }
        internal bool Recording=>writePath!=null;
        // Payloads are stored deflated (the skin topology is ~36 MB raw per patient, ~13 MB packed) with their raw length first; only the hit is inflated.
        static byte[] Pack(byte[] raw)
        {
            var buffer=new MemoryStream();using(var w=new BinaryWriter(buffer,System.Text.Encoding.UTF8,true))w.Write(raw.Length);
            using(var z=new DeflateStream(buffer,System.IO.Compression.CompressionLevel.Optimal,true))z.Write(raw,0,raw.Length);
            return buffer.ToArray();
        }
        static byte[] Unpack(byte[] packed)
        {
            var raw=new byte[BitConverter.ToInt32(packed,0)];
            using var z=new DeflateStream(new MemoryStream(packed,4,packed.Length-4),CompressionMode.Decompress);
            for(int read=0;read<raw.Length;){int k=z.Read(raw,read,raw.Length-read);if(k<=0)throw new EndOfStreamException();read+=k;}
            return raw;
        }
        static Dictionary<string,byte[]> Read(byte[] bytes)
        {
            try
            {
                using var r=new BinaryReader(new MemoryStream(bytes));if(r.ReadString()!=Magic)return null;
                int count=r.ReadInt32();var d=new Dictionary<string,byte[]>();
                for(int i=0;i<count;i++){string key=r.ReadString();int n=r.ReadInt32();d[key]=r.ReadBytes(n);}
                return d;
            }
            catch(EndOfStreamException){Debug.LogWarning("DCL_STARTUP_CACHE MISS reason=format");return null;}
        }
        // SHA-256 over every input of a cached computation; arrays are length-prefixed, null is length -1.
        internal sealed class Key:IDisposable
        {
            readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            // Small appends (lengths, the rows of jagged arrays) are gathered before hashing; the digest does not depend on the chunking (start-up stage 3).
            readonly byte[] gather=new byte[1<<16];int fill;
            void Append(ReadOnlySpan<byte> data)
            {
                if(fill+data.Length>gather.Length){hash.AppendData(gather,0,fill);fill=0;}
                if(data.Length>=gather.Length){hash.AppendData(data);return;}
                data.CopyTo(new Span<byte>(gather,fill,data.Length));fill+=data.Length;
            }
            internal Key(string algorithm){Add(algorithm);}
            internal Key Add(string s){Add(s==null?-1:s.Length);if(s!=null)Append(System.Text.Encoding.UTF8.GetBytes(s));return this;}
            internal Key Add(int v){Span<byte> b=stackalloc byte[4];MemoryMarshal.Write(b,ref v);Append(b);return this;}
            internal Key Add(float v){Span<byte> b=stackalloc byte[4];MemoryMarshal.Write(b,ref v);Append(b);return this;}
            internal Key Add(bool v)=>Add(v?1:0);
            internal Key Add<T>(T[] a)where T:unmanaged{Add(a==null?-1:a.Length);if(a!=null)Append(MemoryMarshal.AsBytes(a.AsSpan()));return this;}
            internal Key Add<T>(T[][] a)where T:unmanaged{Add(a==null?-1:a.Length);if(a!=null)foreach(var x in a)Add(x);return this;}
            internal string Done(){hash.AppendData(gather,0,fill);fill=0;return BitConverter.ToString(hash.GetHashAndReset()).Replace("-","").ToLowerInvariant();}
            public void Dispose()=>hash.Dispose();
        }
        // Raw array payloads (exact float bits); null is length -1.
        internal static void Write<T>(BinaryWriter w,T[] a)where T:unmanaged{w.Write(a==null?-1:a.Length);if(a!=null)w.Write(MemoryMarshal.AsBytes(a.AsSpan()));}
        internal static void Write<T>(BinaryWriter w,T[][] a)where T:unmanaged{w.Write(a==null?-1:a.Length);if(a!=null)foreach(var x in a)Write(w,x);}
        internal static T[] Read<T>(BinaryReader r)where T:unmanaged
        {
            int n=r.ReadInt32();if(n<0)return null;var a=new T[n];ReadInto(r,a);return a;
        }
        // Fills a from the next a.Length values of r in one copy (the exact little-endian bits a value-by-value read would give); no length prefix.
        internal static void ReadInto<T>(BinaryReader r,T[] a)where T:unmanaged
        {
            var bytes=MemoryMarshal.AsBytes(a.AsSpan());
            for(int read=0;read<bytes.Length;){int k=r.Read(bytes.Slice(read));if(k<=0)throw new EndOfStreamException();read+=k;}
        }
        internal static T[][] ReadJagged<T>(BinaryReader r)where T:unmanaged{int n=r.ReadInt32();if(n<0)return null;var a=new T[n][];for(int i=0;i<n;i++)a[i]=Read<T>(r);return a;}
    }
}
