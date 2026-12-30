using System;
using UnityEngine;

namespace DCL.Surgery
{
    // The two disconnected kidney components have independent control states but one visible mesh.
    internal sealed class KidneyPairMotion : IDisposable
    {
        readonly MeshFilter target;readonly Mesh original,display;readonly GameObject[] hosts=new GameObject[2];readonly TissueOrganMotion[] motions=new TissueOrganMotion[2];
        readonly bool[] firstMask;readonly bool[] initialized=new bool[2];readonly Vector3[] rest,combined,normals;readonly System.Collections.Generic.List<Vector3> firstVertices=new System.Collections.Generic.List<Vector3>(),secondVertices=new System.Collections.Generic.List<Vector3>(),firstNormals=new System.Collections.Generic.List<Vector3>(),secondNormals=new System.Collections.Generic.List<Vector3>();int selected=-1;
        public MeshFilter Filter=>target;
        public bool OwnsCurrentMesh=>target!=null&&target.sharedMesh==display;
        public bool ReleasePending=>Array.Exists(motions,m=>m!=null&&m.ReleasePending);
        public bool Suspended=>Array.Exists(motions,m=>m!=null&&m.Suspended);
        public float MaximumOffset=>Mathf.Max(motions[0].MaximumOffset,motions[1].MaximumOffset);
        public bool SelectedFirst=>selected==0;
        public Vector3 RestVertex(int index)=>rest[index];
        public KidneyPairMotion(MeshFilter target,bool[] mask,float compliance,float inverseMass,float damping,int iterations,float maximum,float fixedStep,bool correct,int parallelChunks,bool compliantGrab=false)
        {
            if(parallelChunks<=0)throw new ArgumentException("Invalid kidney parallel work budget");
            this.target=target;original=target.sharedMesh;firstMask=(bool[])mask.Clone();rest=original.vertices;combined=new Vector3[rest.Length];normals=new Vector3[rest.Length];
            if(firstMask.Length!=rest.Length)throw new ArgumentException("Kidney component mask length");
            Array.Copy(rest,combined,rest.Length);display=UnityEngine.Object.Instantiate(original);display.name=original.name+" paired kidney motion";display.MarkDynamic();
            try
            {
                for(int k=0;k<2;k++)
                {
                    hosts[k]=new GameObject("kidney motion "+k);hosts[k].transform.SetParent(target.transform,false);var filter=hosts[k].AddComponent<MeshFilter>();filter.sharedMesh=original;
                    var active=new bool[mask.Length];for(int i=0;i<mask.Length;i++)active[i]=k==0?mask[i]:!mask[i];
                    motions[k]=new TissueOrganMotion(filter,compliance,inverseMass,damping,iterations,maximum,fixedStep,null,true,correct,active,true,0,compliantGrab);
                    motions[k].CandidateParallelChunks=parallelChunks;
                }
                target.sharedMesh=display;
            }
            catch(Exception failure){try{Dispose();}catch(Exception cleanup){throw new OrganCleanupException("Kidney pair construction cleanup failed",new[]{failure,cleanup});}throw;}
        }
        void EnsureOwner(){if(!OwnsCurrentMesh)throw new InvalidOperationException("Kidney pair no longer owns the visible mesh");}
        public void Select(int vertex){EnsureOwner();selected=firstMask[vertex]?0:1;}
        public void BindLocalContact(int a,int b,int c,Vector3 weights,float tolerance,float radius,float strength,float softStart,int iterations){EnsureOwner();if(selected<0)throw new InvalidOperationException("No kidney component selected");motions[selected].BindLocalContact(a,b,c,weights,tolerance,radius,strength,softStart,iterations);}
        public void Grab(Vector3 anchor,Vector3 offset){EnsureOwner();if(selected<0)throw new InvalidOperationException("No kidney component selected");motions[selected].Grab(anchor,offset);}
        public void Release(bool afterStep){if(selected<0)return;if(afterStep)motions[selected].ReleaseAfterStep();else if(!motions[selected].ReleasePending)motions[selected].Release();selected=-1;}
        public void Step(float dt,Vector3 gravity)
        {
            EnsureOwner();
            // Initialize both normals once; keep one step for input validation when both are idle.
            for(int i=0;i<motions.Length;i++)if(!initialized[i]||motions[i].Active||(i==0&&!motions[1].Active)){motions[i].Step(dt,gravity);initialized[i]=true;}
            var first=motions[0].Filter.sharedMesh;var second=motions[1].Filter.sharedMesh;first.GetVertices(firstVertices);second.GetVertices(secondVertices);first.GetNormals(firstNormals);second.GetNormals(secondNormals);
            if(firstVertices.Count!=rest.Length||secondVertices.Count!=rest.Length||firstNormals.Count!=rest.Length||secondNormals.Count!=rest.Length)throw new InvalidOperationException("Kidney composite mesh changed");
            for(int i=0;i<rest.Length;i++){combined[i]=firstMask[i]?firstVertices[i]:secondVertices[i];normals[i]=firstMask[i]?firstNormals[i]:secondNormals[i];}
            display.vertices=combined;display.normals=normals;display.RecalculateBounds();
        }
        public bool TryCurrentVertex(int index,out Vector3 value){value=default;if(!OwnsCurrentMesh||index<0||index>=combined.Length)return false;value=combined[index];return true;}
        public (float maximum,bool finite) Audit(){float max=0;bool finite=true;var v=display.vertices;for(int i=0;i<v.Length;i++){finite&=float.IsFinite(v[i].x)&&float.IsFinite(v[i].y)&&float.IsFinite(v[i].z);max=Mathf.Max(max,target.transform.TransformVector(v[i]-rest[i]).magnitude);}return(max,finite);}
        public bool OtherComponentUnchanged(){if(selected<0)return false;var v=display.vertices;for(int i=0;i<v.Length;i++)if(firstMask[i]!=(selected==0)&&!v[i].Equals(rest[i]))return false;return true;}
        static void Destroy(UnityEngine.Object o){if(o==null)return;if(Application.isPlaying)UnityEngine.Object.Destroy(o);else UnityEngine.Object.DestroyImmediate(o);}
        public void Dispose()
        {
            var errors=new System.Collections.Generic.List<Exception>();
            try{if(OwnsCurrentMesh)target.sharedMesh=original;}catch(Exception e){errors.Add(e);}
            for(int i=0;i<2;i++){try{motions[i]?.Dispose();}catch(Exception e){errors.Add(e);}try{Destroy(hosts[i]);}catch(Exception e){errors.Add(e);}}
            try{Destroy(display);}catch(Exception e){errors.Add(e);}if(errors.Count>0)throw new OrganCleanupException("Kidney pair cleanup failed",errors);
        }
    }
}
