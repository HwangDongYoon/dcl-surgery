using System;
using Unity.Collections;
using Unity.Mathematics;

namespace DCL.SoftTissue
{
    // Signed distance grid of the peritoneal cavity: negative inside, positive outside, metres. Trilinear sampling; outside the grid the
    // distance continues as the clamped sample plus the distance to the grid box, so escaping particles are always pushed back in.
    public struct CavityField : IDisposable
    {
        [ReadOnly] public NativeArray<float> values;public float3 origin;public float cell;public int3 size;
        public bool IsCreated=>values.IsCreated;
        public CavityField(int3 size,float3 origin,float cell,Allocator allocator){this.size=size;this.origin=origin;this.cell=cell;values=new NativeArray<float>(size.x*size.y*size.z,allocator);}
        public int Index(int x,int y,int z)=>x+size.x*(y+size.y*z);
        public float3 Position(int x,int y,int z)=>origin+new float3(x,y,z)*cell;
        public float Distance(float3 p)
        {
            var g=(p-origin)/cell;var hi=(float3)(size-1);var c=math.clamp(g,0,hi);float outside=math.length((g-c)*cell);
            var i=(int3)math.floor(math.min(c,hi-1e-4f));var f=c-i;
            int b=Index(i.x,i.y,i.z),sx=1,sy=size.x,sz=size.x*size.y;
            float x00=math.lerp(values[b],values[b+sx],f.x),x10=math.lerp(values[b+sy],values[b+sy+sx],f.x),x01=math.lerp(values[b+sz],values[b+sz+sx],f.x),x11=math.lerp(values[b+sz+sy],values[b+sz+sy+sx],f.x);
            return math.lerp(math.lerp(x00,x10,f.y),math.lerp(x01,x11,f.y),f.z)+outside;
        }
        public float3 Gradient(float3 p)
        {
            float e=cell*0.5f;var g=new float3(Distance(p+new float3(e,0,0))-Distance(p-new float3(e,0,0)),Distance(p+new float3(0,e,0))-Distance(p-new float3(0,e,0)),Distance(p+new float3(0,0,e))-Distance(p-new float3(0,0,e)));
            float l=math.length(g);return l>1e-12f?g/l:new float3(0,1,0);
        }
        public void Dispose(){if(values.IsCreated)values.Dispose();}
    }
}
