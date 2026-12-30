using Unity.Burst;
using UnityEngine;

namespace DCL.Surgery.Kernels
{
    // One flattened BVH node. The left child is always the next node; right == -1 marks a leaf.
    public struct DistanceNode { public Vector3 min,max;public int right,start,count; }
    // One triangle in BVH leaf order, with the edges the ray test uses (computed with the same rounding as the query).
    public struct DistanceTriangle { public Vector3 a,b,c,e1,e2;public int face; }

    // Burst copy of SignedMeshDistance.TryDistance: nearest triangle plus three axis-ray parity votes.
    // Arithmetic follows the managed code, with Mono's double-precision intermediates and float rounding at stores; any case
    // the managed code resolves with its double-precision topology parity is returned as Fallback.
    [BurstCompile]
    public static unsafe class SignedDistanceKernel
    {
        public const byte Fail=0,Ok=1,Fallback=2;
        const int StackSize=128,HitCapacity=64;

        // Safe entry for Assembly-CSharp, which is compiled without unsafe code.
        public static void Query(int first,int last,Vector3[] points,DistanceTriangle[] tris,DistanceNode[] nodes,float tolerance,float[] signed,Vector3[] nearest,int[] face,byte[] status)
        {
            fixed(Vector3* p=points)fixed(DistanceTriangle* t=tris)fixed(DistanceNode* n=nodes)fixed(float* s=signed)fixed(Vector3* c=nearest)fixed(int* f=face)fixed(byte* r=status)
                QueryRange(first,last,p,t,n,tolerance,s,c,f,r);
        }
        public static void Prepare(Vector3[] vertices,int[] triangles,int[] order,DistanceTriangle[] tris)
        {
            fixed(Vector3* v=vertices)fixed(int* t=triangles)fixed(int* o=order)fixed(DistanceTriangle* d=tris)PrepareRange(order.Length,v,t,o,d);
        }
        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard,CompileSynchronously=true)]
        public static void PrepareRange(int count,Vector3* vertices,int* triangles,int* order,DistanceTriangle* tris)
        {
            for(int i=0;i<count;i++){int f=order[i]*3;var a=vertices[triangles[f]];var b=vertices[triangles[f+1]];var c=vertices[triangles[f+2]];tris[i]=new DistanceTriangle{a=a,b=b,c=c,e1=Sub(b,a),e2=Sub(c,a),face=order[i]};}
        }

        // True only when the direct call runs Burst code; the managed fallback returns false.
        [BurstDiscard] static void ManagedOnly(ref bool burst)=>burst=false;
        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard,CompileSynchronously=true)]
        public static bool BurstProbe(){bool burst=true;ManagedOnly(ref burst);return burst;}

        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard,CompileSynchronously=true)]
        public static void QueryRange(int first,int last,Vector3* points,DistanceTriangle* tris,DistanceNode* nodes,float tolerance,float* signed,Vector3* nearest,int* face,byte* status)
        {
            for(int i=first;i<last;i++)status[i]=One(points[i],tris,nodes,tolerance,out signed[i],out nearest[i],out face[i]);
        }

        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        static bool Finite(Vector3 v)=>Finite(v.x)&&Finite(v.y)&&Finite(v.z);
        static Vector3 Sub(Vector3 a,Vector3 b)=>new Vector3((float)((double)a.x-b.x),(float)((double)a.y-b.y),(float)((double)a.z-b.z));
        static Vector3 Add(Vector3 a,Vector3 b)=>new Vector3((float)((double)a.x+b.x),(float)((double)a.y+b.y),(float)((double)a.z+b.z));
        static Vector3 Mul(Vector3 a,float d)=>new Vector3((float)((double)a.x*d),(float)((double)a.y*d),(float)((double)a.z*d));
        static float Dot(Vector3 a,Vector3 b)=>(float)((double)a.x*b.x+(double)a.y*b.y+(double)a.z*b.z);
        static Vector3 Cross(Vector3 a,Vector3 b)=>new Vector3((float)((double)a.y*b.z-(double)a.z*b.y),(float)((double)a.z*b.x-(double)a.x*b.z),(float)((double)a.x*b.y-(double)a.y*b.x));
        static float Max(float a,float b)=>a>b?a:b;

        static float NodeDistanceSquared(in DistanceNode node,Vector3 point)
        {var lo=node.min;var hi=node.max;float dx=point.x<lo.x?(float)((double)lo.x-point.x):point.x>hi.x?(float)((double)point.x-hi.x):0,dy=point.y<lo.y?(float)((double)lo.y-point.y):point.y>hi.y?(float)((double)point.y-hi.y):0,dz=point.z<lo.z?(float)((double)lo.z-point.z):point.z>hi.z?(float)((double)point.z-hi.z):0;float result=0;result=(float)(result+(double)dx*dx);result=(float)(result+(double)dy*dy);result=(float)(result+(double)dz*dz);return result;}

        static Vector3 Closest(Vector3 p,Vector3 a,Vector3 b,Vector3 c)
        {
            var ab=Sub(b,a);var ac=Sub(c,a);var ap=Sub(p,a);float d1=Dot(ab,ap),d2=Dot(ac,ap);if(d1<=0&&d2<=0)return a;
            var bp=Sub(p,b);float d3=Dot(ab,bp),d4=Dot(ac,bp);if(d3>=0&&d4<=d3)return b;float vc=(float)((double)d1*d4-(double)d3*d2);if(vc<=0&&d1>=0&&d3<=0)return Add(a,Mul(ab,(float)(d1/((double)d1-d3))));
            var cp=Sub(p,c);float d5=Dot(ab,cp),d6=Dot(ac,cp);if(d6>=0&&d5<=d6)return c;float vb=(float)((double)d5*d2-(double)d1*d6);if(vb<=0&&d2>=0&&d6<=0)return Add(a,Mul(ac,(float)(d2/((double)d2-d6))));
            float va=(float)((double)d3*d6-(double)d5*d4);if(va<=0&&((double)d4-d3)>=0&&((double)d5-d6)>=0)return Add(b,Mul(Sub(c,b),(float)(((double)d4-d3)/(((double)d4-d3)+((double)d5-d6)))));
            float denominator=(float)(1/((double)va+vb+vc));return Add(Add(a,Mul(ab,(float)((double)vb*denominator))),Mul(ac,(float)((double)vc*denominator)));
        }

        // Same visiting order as the recursive managed search: nearer child first, prune when lowerBound > best.
        static bool Nearest(DistanceNode* nodes,DistanceTriangle* tris,Vector3 point,ref float best,ref Vector3 closest,ref int face)
        {
            int* stack=stackalloc int[StackSize];float* bounds=stackalloc float[StackSize];int top=0;stack[0]=0;bounds[0]=NodeDistanceSquared(nodes[0],point);top=1;
            while(top>0)
            {
                top--;int index=stack[top];float lowerBound=bounds[top];if(lowerBound>best)continue;var node=nodes[index];
                if(node.right>=0)
                {
                    int left=index+1;float a=NodeDistanceSquared(nodes[left],point),b=NodeDistanceSquared(nodes[node.right],point);if(top+2>StackSize)return false;
                    if(a<=b){stack[top]=node.right;bounds[top]=b;stack[top+1]=left;bounds[top+1]=a;}else{stack[top]=left;bounds[top]=a;stack[top+1]=node.right;bounds[top+1]=b;}top+=2;continue;
                }
                for(int i=node.start;i<node.start+node.count;i++){var t=tris+i;var p=Closest(point,t->a,t->b,t->c);var delta=Sub(p,point);float d=Dot(delta,delta);if(d<best){best=d;closest=p;face=t->face;}}
            }
            return true;
        }

        // Returns false when the hit buffer or stack overflows; the caller then falls back to the managed path.
        static bool Crossings(DistanceNode* nodes,DistanceTriangle* tris,Vector3 origin,Vector3 direction,int axis,float* hits,ref int hitCount)
        {
            int* stack=stackalloc int[StackSize];int top=1;stack[0]=0;
            while(top>0)
            {
                int index=stack[--top];var node=nodes[index];var lo=node.min;var hi=node.max;if(!Finite(origin)||!Finite(lo)||!Finite(hi))continue;
                bool intersects=axis==0?origin.x<=hi.x&&origin.y>=lo.y&&origin.y<=hi.y&&origin.z>=lo.z&&origin.z<=hi.z:axis==1?origin.y<=hi.y&&origin.x>=lo.x&&origin.x<=hi.x&&origin.z>=lo.z&&origin.z<=hi.z:origin.z<=hi.z&&origin.x>=lo.x&&origin.x<=hi.x&&origin.y>=lo.y&&origin.y<=hi.y;
                if(!intersects)continue;
                if(node.right>=0){if(top+2>StackSize)return false;stack[top]=node.right;stack[top+1]=index+1;top+=2;continue;}
                for(int i=node.start;i<node.start+node.count;i++)
                {
                    var t=tris+i;var a=t->a;var e1=t->e1;var e2=t->e2;var cross=Cross(direction,e2);float det=Dot(e1,cross);if(det==0)continue;
                    var offset=Sub(origin,a);float u=(float)((double)Dot(offset,cross)/det);if(u<0||u>1)continue;var q=Cross(offset,e1);float v=(float)((double)Dot(direction,q)/det);if(v<0||(double)u+v>1)continue;float distance=(float)((double)Dot(e2,q)/det);
                    if(Finite(distance)&&distance>0){if(hitCount>=HitCapacity)return false;hits[hitCount++]=distance;}
                }
            }
            return true;
        }

        // Parity of distinct crossings; returns Fallback-worthy failure through ok=false.
        static bool Inside(DistanceNode* nodes,DistanceTriangle* tris,Vector3 point,Vector3 direction,Vector3 jitter,int axis,float tolerance,out bool ambiguous,out bool ok)
        {
            float* hits=stackalloc float[HitCapacity];int count=0;ambiguous=false;ok=Crossings(nodes,tris,Add(point,jitter),direction,axis,hits,ref count);if(!ok)return false;
            for(int i=1;i<count;i++){float key=hits[i];int j=i-1;while(j>=0&&hits[j]>key){hits[j+1]=hits[j];j--;}hits[j+1]=key;}
            int unique=0;float previous=float.NegativeInfinity;for(int i=0;i<count;i++){if((double)hits[i]-previous>tolerance){unique++;previous=hits[i];}else ambiguous=true;}
            return unique%2!=0;
        }

        static byte One(Vector3 point,DistanceTriangle* tris,DistanceNode* nodes,float tolerance,out float signedDistance,out Vector3 nearest,out int face)
        {
            signedDistance=0;nearest=default;face=-1;if(!Finite(point))return Fail;float best=float.PositiveInfinity;
            if(!Nearest(nodes,tris,point,ref best,ref nearest,ref face))return Fallback;
            if(!Finite(best)||best<0||face<0||!Finite(nearest))return Fail;float distance=(float)System.Math.Sqrt(best);if(distance<=2.0*tolerance)return Ok;
            var lo=nodes[0].min;var hi=nodes[0].max;float margin=(float)(2.0*tolerance+(double)(8*1.1920929e-7f)*Max(Max(System.Math.Abs(lo.x),System.Math.Abs(hi.x)),Max(Max(System.Math.Abs(lo.y),System.Math.Abs(hi.y)),Max(System.Math.Abs(lo.z),System.Math.Abs(hi.z)))));
            if(point.x<(double)lo.x-margin||point.x>(double)hi.x+margin||point.y<(double)lo.y-margin||point.y>(double)hi.y+margin||point.z<(double)lo.z-margin||point.z>(double)hi.z+margin){signedDistance=distance;return Ok;}
            bool x=Inside(nodes,tris,point,new Vector3(1,0,0),new Vector3(0,tolerance/2,tolerance),0,tolerance,out bool ax,out bool okx);if(!okx)return Fallback;
            bool y=Inside(nodes,tris,point,new Vector3(0,1,0),new Vector3(tolerance/2,0,tolerance),1,tolerance,out bool ay,out bool oky);if(!oky)return Fallback;
            bool z=Inside(nodes,tris,point,new Vector3(0,0,1),new Vector3(tolerance/2,tolerance,0),2,tolerance,out bool az,out bool okz);if(!okz)return Fallback;
            if(ax||ay||az||x!=y||y!=z)return Fallback;signedDistance=x?-distance:distance;return Finite(signedDistance)?Ok:Fail;
        }
    }
}
