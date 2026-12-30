using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Experimental smooth interpolation; no measured tissue properties.
    public sealed class TissueSkinGridEmbedding
    {
        readonly struct Cell
        {
            internal readonly int A,B,C,D;
            internal readonly float U,V;
            internal Cell(int a,int b,int c,int d,float u,float v){A=a;B=b;C=c;D=d;U=u;V=v;}
        }
        readonly Cell[] cells; readonly bool[] boundary; readonly int side;
        readonly int controlCount,vertexCount; readonly byte[] spreadIndices; readonly float[] spreadWeights;
        static float Weight(float distance){float t=Mathf.Abs(distance);if(t>=2)return 0;if(t>=1){float q=2-t;return q*q*q/6;}return (4-6*t*t+3*t*t*t)/6;}
        static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        public TissueSkinGridEmbedding(int count,Vector3[] vertices,Vector3 anchor,float radiusX,float radiusZ,int side,bool spread=false)
        {
            if(count<side*side||vertices==null||!Finite(anchor)||!float.IsFinite(radiusX)||radiusX<=0||!float.IsFinite(radiusZ)||radiusZ<=0||side<3||side>9||side%2==0)throw new ArgumentException("Invalid skin lattice embedding");
            this.side=side;boundary=spread?null:new bool[vertices.Length];controlCount=count;vertexCount=vertices.Length;spreadIndices=spread?new byte[checked(vertices.Length*16)]:null;spreadWeights=spread?new float[checked(vertices.Length*16)]:null;cells=spread?null:new Cell[vertices.Length];int half=side/2;
            for(int i=0;i<vertices.Length;i++)
            {
                var p=vertices[i];if(!Finite(p))throw new ArgumentException("Nonfinite skin vertex");
                float gx=(Mathf.Clamp((p.x-anchor.x)/radiusX,-1,1)+1)*half,gz=(Mathf.Clamp((p.z-anchor.z)/radiusZ,-1,1)+1)*half;
                if(spread){int bx=Mathf.FloorToInt(gx),bz=Mathf.FloorToInt(gz),n=i*16;for(int zz=bz-1;zz<=bz+2;zz++)for(int xx=bx-1;xx<=bx+2;xx++){int rx=xx<0?-xx:xx>=side?2*(side-1)-xx:xx,rz=zz<0?-zz:zz>=side?2*(side-1)-zz:zz;float sign=(xx<0||xx>=side?-1:1)*(zz<0||zz>=side?-1:1);spreadIndices[n]=checked((byte)(rz*side+rx));spreadWeights[n++]=sign*Weight(gx-xx)*Weight(gz-zz);}}
                else{boundary[i]=gx==0||gz==0||gx==side-1||gz==side-1;int x=Mathf.Min((int)gx,side-2),z=Mathf.Min((int)gz,side-2);float u=gx-x,v=gz-z;cells[i]=new Cell(z*side+x,z*side+x+1,(z+1)*side+x,(z+1)*side+x+1,u*u*(3-2*u),v*v*(3-2*v));}
            }
        }
        public Vector3[] Offsets(Vector3[] rest,Vector3[] current,int chunks)
        {
            ValidateControls(rest,current,chunks);var result=new Vector3[vertexCount];OffsetsInto(rest,current,chunks,result);return result;
        }
        void ValidateControls(Vector3[] rest,Vector3[] current,int chunks)
        {if(rest==null||current==null||rest.Length!=controlCount||current.Length!=controlCount||chunks<1||chunks>32)throw new ArgumentException("Invalid skin lattice controls");}
        internal void OffsetsInto(Vector3[] rest,Vector3[] current,int chunks,Vector3[] result)
        {
            ValidateControls(rest,current,chunks);if(result==null||result.Length!=vertexCount||ReferenceEquals(result,rest)||ReferenceEquals(result,current))throw new ArgumentException("Invalid skin lattice output");
            // Only skip boundary interpolation when pinned controls are positive zero and intermediate arithmetic cannot overflow.
            var delta=new Vector3[controlCount];bool boundaryFixed=boundary!=null;for(int i=0;i<delta.Length;i++){if(!Finite(rest[i])||!Finite(current[i]))throw new ArgumentException("Nonfinite skin lattice control");delta[i]=current[i]-rest[i];if(!Finite(delta[i])||!float.IsFinite(delta[i].sqrMagnitude)||(i<side*side&&(i%side==0||i%side==side-1||i/side==0||i/side==side-1)&&(BitConverter.SingleToInt32Bits(delta[i].x)!=0||BitConverter.SingleToInt32Bits(delta[i].y)!=0||BitConverter.SingleToInt32Bits(delta[i].z)!=0)))boundaryFixed=false;}
            void Evaluate(int first,int last)
            {for(int i=first;i<last;i++){if(boundaryFixed&&boundary[i]){result[i]=Vector3.zero;continue;}if(spreadIndices!=null){float sx=0,sy=0,sz=0;int start=i*16;for(int j=0;j<16;j++){var value=delta[spreadIndices[start+j]];float weight=spreadWeights[start+j];sx+=value.x*weight;sy+=value.y*weight;sz+=value.z*weight;}result[i]=new Vector3(sx,sy,sz);}else{var c=cells[i];result[i]=Vector3.Lerp(Vector3.Lerp(delta[c.A],delta[c.B],c.U),Vector3.Lerp(delta[c.C],delta[c.D],c.U),c.V);}if(!Finite(result[i]))throw new ArithmeticException("Nonfinite skin lattice offset");}}
            if(chunks==1)Evaluate(0,result.Length);else try{System.Threading.Tasks.Parallel.For(0,chunks,chunk=>Evaluate((int)((long)result.Length*chunk/chunks),(int)((long)result.Length*(chunk+1)/chunks)));}
            catch(AggregateException error){foreach(var failure in error.Flatten().InnerExceptions)if(!(failure is ArithmeticException))throw;throw new ArithmeticException("Nonfinite skin lattice offset");}
        }
    }
}
