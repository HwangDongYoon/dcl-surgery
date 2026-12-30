using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Surgery.Kernels
{
    // One place where the ray crosses a triangle: distance along the ray, the triangle's number in mesh.triangles, and its two edge weights.
    public struct SurfaceRayHit { public float distance,u,v;public int triangle; }

    // Every crossing of a ray with a mesh, in triangle order, read from the mesh's own buffers: mesh.vertices and mesh.triangles copy the whole
    // mesh at each call, and the guide search asks for several rays through every drape in each frame of a held spleen.
    // Arithmetic follows SurgeryWorld.TrySurfaceRayManaged, with Mono's double-precision intermediates and float rounding at stores.
    [BurstCompile]
    public static unsafe class SurfaceRayKernel
    {
        // Number of crossings written to hits; -1 when the mesh layout is not read here or there are more crossings than room (the caller then takes the managed way).
        public static int Crossings(Mesh mesh,Matrix4x4 matrix,Vector3 origin,Vector3 direction,bool frontOnly,SurfaceRayHit[] hits)
        {
            if(!mesh.isReadable||mesh.GetVertexAttributeFormat(VertexAttribute.Position)!=VertexAttributeFormat.Float32||mesh.GetVertexAttributeDimension(VertexAttribute.Position)!=3)return -1;
            for(int s=0;s<mesh.subMeshCount;s++)if(mesh.GetTopology(s)!=MeshTopology.Triangles)return -1;
            using var data=Mesh.AcquireReadOnlyMeshData(mesh);var m=data[0];if(m.vertexCount==0)return 0;
            int stream=m.GetVertexAttributeStream(VertexAttribute.Position),stride=m.GetVertexBufferStride(stream);var bytes=m.GetVertexData<byte>(stream);
            using var world=new NativeArray<Vector3>(m.vertexCount,Allocator.Temp,NativeArrayOptions.UninitializedMemory);var points=(Vector3*)NativeArrayUnsafeUtility.GetUnsafePtr(world);
            Transform((byte*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(bytes)+m.GetVertexAttributeOffset(VertexAttribute.Position),stride,m.vertexCount,&matrix,points);
            int count=0,first=0;bool wide=m.indexFormat==IndexFormat.UInt32;var indices=m.GetIndexData<byte>();var index=(byte*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(indices);
            fixed(SurfaceRayHit* h=hits)for(int s=0;s<m.subMeshCount&&count>=0;s++)
            {var part=m.GetSubMesh(s);count=Scan(points,index+(long)part.indexStart*(wide?4:2),(byte)(wide?1:0),part.baseVertex,part.indexCount/3,first,&origin,&direction,(byte)(frontOnly?1:0),h,count,hits.Length);first+=part.indexCount/3;}
            return count;
        }
        // The furthest crossing up to reach with loose triangles, three corners each; 0 without one. A knot asks for some twenty rays through the
        // thousands of fat triangles around it: in Mono eight knots took 40 to 90 ms at stage 9 (N511).
        public static float Furthest(Vector3[] corners,int count,Vector3 origin,Vector3 direction,float reach){fixed(Vector3* c=corners)return Furthest(c,count,&origin,&direction,reach);}
        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard,CompileSynchronously=true)]
        static float Furthest(Vector3* corners,int count,Vector3* origin,Vector3* direction,float reach)
        {
            var from=*origin;var d=*direction;float over=0;
            for(int i=0;i<count;i+=3)
            {
                var a=corners[i];var e1=Sub(corners[i+1],a);var e2=Sub(corners[i+2],a);var h=Cross(d,e2);float det=Dot(e1,h);if((det<0?-det:det)<1e-14f)continue;
                var o=Sub(from,a);float u=Dot(o,h)/det;if(u<0||u>1)continue;var k=Cross(o,e1);float w=Dot(d,k)/det;if(w<0||u+w>1)continue;float t=Dot(e2,k)/det;if(t>over&&t<=reach)over=t;
            }
            return over;
        }
        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard,CompileSynchronously=true)]
        static void Transform(byte* source,int stride,int count,Matrix4x4* matrix,Vector3* world)
        {
            var m=*matrix;
            for(int i=0;i<count;i++)
            {
                var p=*(Vector3*)(source+(long)i*stride);
                world[i]=new Vector3((float)((double)m.m00*p.x+(double)m.m01*p.y+(double)m.m02*p.z+m.m03),(float)((double)m.m10*p.x+(double)m.m11*p.y+(double)m.m12*p.z+m.m13),(float)((double)m.m20*p.x+(double)m.m21*p.y+(double)m.m22*p.z+m.m23));
            }
        }
        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard,CompileSynchronously=true)]
        static int Scan(Vector3* world,byte* index,byte wide,int baseVertex,int triangles,int first,Vector3* origin,Vector3* direction,byte frontOnly,SurfaceRayHit* hits,int count,int capacity)
        {
            var o=*origin;var d=*direction;
            for(int i=0;i<triangles;i++)
            {
                int ia,ib,ic;if(wide!=0){var t=(int*)index+i*3L;ia=t[0];ib=t[1];ic=t[2];}else{var t=(ushort*)index+i*3L;ia=t[0];ib=t[1];ic=t[2];}
                var a=world[ia+baseVertex];var e1=Sub(world[ib+baseVertex],a);var e2=Sub(world[ic+baseVertex],a);
                var p=Cross(d,e2);float determinant=Dot(e1,p);if(!Finite(determinant)||determinant==0||(frontOnly!=0&&determinant<0))continue;
                var offset=Sub(o,a);float u=Dot(offset,p)/determinant;if(!Finite(u)||u<0||u>1)continue;
                var q=Cross(offset,e1);float v=Dot(d,q)/determinant;if(!Finite(v)||v<0||(double)u+v>1)continue;
                float distance=Dot(e2,q)/determinant;if(!Finite(distance)||distance<=0)continue;
                if(count==capacity)return -1;hits[count++]=new SurfaceRayHit{distance=distance,u=u,v=v,triangle=first+i};
            }
            return count;
        }
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        static Vector3 Sub(Vector3 a,Vector3 b)=>new Vector3((float)((double)a.x-b.x),(float)((double)a.y-b.y),(float)((double)a.z-b.z));
        static float Dot(Vector3 a,Vector3 b)=>(float)((double)a.x*b.x+(double)a.y*b.y+(double)a.z*b.z);
        static Vector3 Cross(Vector3 a,Vector3 b)=>new Vector3((float)((double)a.y*b.z-(double)a.z*b.y),(float)((double)a.z*b.x-(double)a.x*b.z),(float)((double)a.x*b.y-(double)a.y*b.x));
    }
}
