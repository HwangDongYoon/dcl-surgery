using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // The fat sheet around the hilar vessels is kept while everything it is made of is the same (#236). Building it took most of each vessel
    // redraw, also when an action changed nothing about it. It is kept in two steps: the plain sheet (SpleenCapsule.Ligament) and the sheet
    // finished over the veins, the ties and the organ (FinishFat). The inputs are compared bit by bit; the patient's surface and the laid cloth,
    // too large for that, by the number their one writer raises. Profile values and the relief map do not change while this world lives.
    // Within the plain sheet each run of joined branches is kept by itself: a cut changes the run it is made in, not the earlier stumps.
    sealed class KeptInputs
    {
        int[] now=new int[4096],kept=new int[4096];int count,keptCount=-1;
        public void Begin()=>count=0;
        public void Add(int value){if(count==now.Length)Array.Resize(ref now,2*count);now[count++]=value;}
        public void Add(long value){Add((int)value);Add((int)(value>>32));}
        public void Add(bool value)=>Add(value?1:0);
        public void Add(float value)=>Add(BitConverter.SingleToInt32Bits(value));
        public void Add(Vector3 p){Add(p.x);Add(p.y);Add(p.z);}
        public void Add(IReadOnlyList<Vector3> points){Add(points.Count);for(int i=0;i<points.Count;i++)Add(points[i]);}
        public void Add(Matrix4x4 m){for(int i=0;i<16;i++)Add(m[i]);}
        public bool Same=>count==keptCount&&now.AsSpan(0,count).SequenceEqual(kept.AsSpan(0,count));
        public void Take(){(now,kept)=(kept,now);keptCount=count;}
        public void Drop()=>keptCount=-1;
    }
    // The plain sheet's runs as last built, by their first branch.
    sealed class KeptFatRuns
    {
        sealed class Run{public readonly KeptInputs inputs=new KeptInputs();public Vector3[] points;public Vector2[] coords;public int[] triangles;public Vector4[] course;}
        readonly Dictionary<int,Run> runs=new Dictionary<int,Run>();
        // Writes everything the run from first to last is made of.
        public Action<KeptInputs,int,int> Describe;public int KeptForTest;
        public void Drop(){foreach(var run in runs.Values)run.inputs.Drop();}
        public bool Take(int first,int last,List<Vector3> v,List<Vector2> uv,List<int> t,List<Vector4> course)
        {
            if(!runs.TryGetValue(first,out var run))runs.Add(first,run=new Run());
            run.inputs.Begin();run.inputs.Add(last);Describe(run.inputs,first,last);if(!run.inputs.Same){run.inputs.Drop();return false;}
            int start=v.Count;v.AddRange(run.points);uv.AddRange(run.coords);foreach(int i in run.triangles)t.Add(start+i);course.AddRange(run.course);KeptForTest++;return true;
        }
        public void Store(int first,int last,int start,int firstIndex,List<Vector3> v,List<Vector2> uv,List<int> t,List<Vector4> course)
        {
            var run=runs[first];int count=v.Count-start;run.points=v.GetRange(start,count).ToArray();run.coords=uv.GetRange(start,count).ToArray();run.course=course.GetRange(start,count).ToArray();
            run.triangles=new int[t.Count-firstIndex];for(int i=0;i<run.triangles.Length;i++)run.triangles[i]=t[firstIndex+i]-start;run.inputs.Take();
        }
    }
    public sealed partial class SurgeryWorld
    {
        readonly KeptInputs plainInputs=new KeptInputs(),finishedInputs=new KeptInputs();readonly KeptFatRuns fatRuns=new KeptFatRuns();SurfaceProjection plainPatient;long plainBuilds;readonly List<Vector3> tubePoints=new List<Vector3>();
        // Self-test: every kept sheet is compared with a fresh one.
        internal static bool CheckFatForTest;internal int PlainFatKeptForTest,FinishedFatKeptForTest,FatChecksForTest;internal int FatRunsKeptForTest=>fatRuns.KeptForTest;bool fatCheckRunning;

        // Restart, resume, change of stage or patient, home, end and anatomy view all come through SetStage.
        void DropFat(){plainInputs.Drop();finishedInputs.Drop();fatRuns.Drop();}
        // tieRings lists the ties in the order they were last drawn, which changes with every redraw.
        IEnumerable<(int branch,int slot,Vector3[] ring,float amount)> TiesInOrder(){for(int b=0;b<vesselPaths.Count;b++)for(int slot=0;slot<3;slot++)if(tieRings.TryGetValue((b,slot),out var tie))yield return (b,slot,tie.ring,tie.amount);}
        void AddOrgan(KeptInputs to)
        {
            to.Add(SpleenRemoved);if(SpleenRemoved)return;
            var turn=spleen.transform.rotation;to.Add(spleen.transform.position);to.Add(turn.x);to.Add(turn.y);to.Add(turn.z);to.Add(turn.w);to.Add(spleenSectionVertices);
        }
        bool PlainFatSame(List<Vector3[]> lines,List<bool> joined,List<bool> hilar,List<float> radii,bool onSupport)
        {
            if(everyFloorSample||!ReferenceEquals(plainPatient,existing.PatientProjection)){DropFat();plainPatient=existing.PatientProjection;}
            void Describe(KeptInputs to,int first,int last)
            {
                for(int i=first;i<=last;i++){to.Add(lines[i]);to.Add(joined[i]);to.Add(hilar[i]);to.Add(radii[i]);}
                AddOrgan(to);to.Add(onSupport);if(!onSupport)return;
                to.Add(existing.FieldZ);to.Add(supportPad.activeInHierarchy);to.Add(supportPad.transform.localToWorldMatrix);
                to.Add(procedureVisuals.ClothHeightRevision);to.Add(existing.PatientProjection?.ChangeRevision??-1);
            }
            fatRuns.Describe=Describe;plainInputs.Begin();plainInputs.Add(lines.Count);Describe(plainInputs,0,lines.Count-1);return plainInputs.Same;
        }
        void TakePlainFat(){plainInputs.Take();plainBuilds++;}
        bool FinishedFatSame()
        {
            var to=finishedInputs;to.Begin();to.Add(plainBuilds);AddOrgan(to);to.Add(ligament.transform.localToWorldMatrix);
            for(int b=0;b<vesselPaths.Count;b++)
            {
                to.Add(BranchCut(b));to.Add(vesselPaths[b]);
                if(b%2==1)foreach(var part in new[]{vessels[b],distalVessels[b]}){to.Add(part.GetComponent<MeshRenderer>().enabled);part.GetComponent<MeshFilter>().sharedMesh.GetVertices(tubePoints);to.Add(tubePoints);}
            }
            foreach(var tie in TiesInOrder()){to.Add(tie.branch);to.Add(tie.slot);to.Add(tie.amount);to.Add(tie.ring);}
            return to.Same;
        }
        // The same redraw once more, now without anything kept.
        void CheckFat()
        {
            if(!CheckFatForTest||fatCheckRunning)return;
            (Vector3[],Vector3[],Color[],Vector2[],int[],Bounds) Read(Mesh m)=>(m.vertices,m.normals,m.colors,m.uv,m.triangles,m.bounds);
            var sheets=new[]{ligament.GetComponent<MeshFilter>().sharedMesh,ligamentCourseMesh,ligamentBackMesh};var shown=Array.ConvertAll(sheets,Read);
            FatChecksForTest++;fatCheckRunning=true;try{DropFat();UpdatePedicles();}finally{fatCheckRunning=false;}
            for(int i=0;i<sheets.Length;i++)
            {
                var a=shown[i];var b=Read(sheets[i]);
                string what=!a.Item1.AsSpan().SequenceEqual(b.Item1)?"vertices":!a.Item2.AsSpan().SequenceEqual(b.Item2)?"normals":!a.Item3.AsSpan().SequenceEqual(b.Item3)?"colours":!a.Item4.AsSpan().SequenceEqual(b.Item4)?"coordinates":!a.Item5.AsSpan().SequenceEqual(b.Item5)?"triangles":!a.Item6.Equals(b.Item6)?"bounds":null;
                if(what!=null)throw new InvalidOperationException("Kept fat sheet differs from a fresh one at stage "+stage+", action "+done.Count+": "+sheets[i].name+" "+what);
            }
        }
        // Self-test: an equal redraw keeps both sheets. An organ surface that swells while the hilum, and with it every vessel line, stays in place
        // changes the sheet, so neither may be kept then.
        internal void AuditKeptFatForTest()
        {
            var mesh=spleen.GetComponent<MeshFilter>().sharedMesh;var rest=mesh.vertices;var swollen=(Vector3[])rest.Clone();int sides=(int)F("spleen.mesh_sides","count");
            for(int i=1;i<rest.Length-1;i++){int j=(i-1)%sides;if(j!=0&&j!=sides/2)swollen[i].y*=1.2f;}
            (int plain,int finished) Kept()=>(PlainFatKeptForTest,FinishedFatKeptForTest);var fat=ligament.GetComponent<MeshFilter>().sharedMesh;
            UpdatePedicles();var before=Kept();UpdatePedicles();if(Kept()!=(before.plain+1,before.finished+1))throw new InvalidOperationException("An equal redraw did not keep the fat sheet");
            var colours=fat.colors;var points=fat.vertices;before=Kept();
            try{mesh.vertices=swollen;UpdatePedicles();if(Kept()!=before)throw new InvalidOperationException("The fat sheet was kept over a changed organ surface");
                if(fat.colors.AsSpan().SequenceEqual(colours)&&fat.vertices.AsSpan().SequenceEqual(points))throw new InvalidOperationException("The swollen organ did not change the fat sheet");}
            finally{mesh.vertices=rest;UpdatePedicles();}
            if(!fat.colors.AsSpan().SequenceEqual(colours)||!fat.vertices.AsSpan().SequenceEqual(points))throw new InvalidOperationException("The fat sheet did not come back with the organ surface");
        }
    }
}
