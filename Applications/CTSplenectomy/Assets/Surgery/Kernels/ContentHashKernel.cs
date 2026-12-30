using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace DCL.Surgery.Kernels
{
    // Order-sensitive 64-bit hash of a mesh's vertex buffers, used only to detect that geometry did not change.
    [BurstCompile]
    public static unsafe class ContentHashKernel
    {
        public static ulong MeshVertices(Mesh mesh)
        {
            using var data=Mesh.AcquireReadOnlyMeshData(mesh);var m=data[0];ulong hash=Seed^(ulong)mesh.vertexCount;
            for(int s=0;s<m.vertexBufferCount;s++){var bytes=m.GetVertexData<byte>(s);hash=Bytes((byte*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(bytes),bytes.Length,hash);}
            return hash;
        }
        // Bit for bit. Mono's own span comparison goes byte by byte: 10 ms for the 8 MB of the organ meshes, against less than 1 ms here (N109).
        public static bool SameBits<T>(System.ReadOnlySpan<T> a,System.ReadOnlySpan<T> b) where T:unmanaged
        {
            if(a.Length!=b.Length)return false;if(a.Length==0)return true;fixed(T* x=a,y=b)return UnsafeUtility.MemCmp(x,y,(long)a.Length*sizeof(T))==0;
        }
        const ulong Seed=14695981039346656037UL,Prime=1099511628211UL;
        [BurstCompile(CompileSynchronously=true)]
        static ulong Bytes(byte* data,int length,ulong hash)
        {
            int words=length/8;ulong* w=(ulong*)data;
            for(int i=0;i<words;i++){hash^=w[i];hash*=Prime;hash^=hash>>29;}
            for(int i=words*8;i<length;i++){hash^=data[i];hash*=Prime;}
            return hash;
        }
    }
}
