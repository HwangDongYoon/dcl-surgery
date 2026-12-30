using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Engineering prototype: no patient-specific stiffness or clinical validation.
    public sealed class TissueMotion
    {
        public readonly struct Edge
        {
            public readonly int A, B;
            public readonly float RestLength, Compliance, StrainStiffening;
            public Edge(int a, int b, float restLength, float compliance, float strainStiffening=0)
            { A=a; B=b; RestLength=restLength; Compliance=compliance; StrainStiffening=strainStiffening; }
        }
        readonly Vector3[] rest, position, velocity, previous;
        Vector3[] lastPosition,lastVelocity,lastTarget;
        readonly float[] inverseMass, lambda, grabCompliance;
        readonly Vector3[] grabLambda;
        readonly bool[] grabbed;
        readonly Vector3[] grabTarget;
        readonly Edge[] edges;
        static bool Finite(float n)=>float.IsFinite(n);
        static bool Finite(Vector3 v)=>Finite(v.x)&&Finite(v.y)&&Finite(v.z);
        public static float StepDamping(float damping,float dt,float referenceStep)
        {
            if(!Finite(damping)||damping<0||damping>1||!Finite(dt)||dt<=0||!Finite(referenceStep)||referenceStep<=0)throw new ArgumentException("Invalid damping step");
            return dt==referenceStep?damping:Mathf.Pow(damping,dt/referenceStep);
        }
        public int Count=>position.Length;
        public Vector3 Position(int index)=>position[index];
        internal float MaximumEdgeResidualForTest
        {get{float maximum=0;foreach(var edge in edges){float residual=Mathf.Abs(Vector3.Distance(position[edge.A],position[edge.B])-edge.RestLength);if(!float.IsFinite(residual))throw new ArithmeticException("Invalid edge residual");maximum=Mathf.Max(maximum,residual);}return maximum;}}
        public TissueMotion(Vector3[] vertices, float[] masses, Edge[] constraints)
        {
            if(vertices==null||masses==null||constraints==null||vertices.Length==0||vertices.Length!=masses.Length)throw new ArgumentException("Invalid tissue inputs");
            rest=(Vector3[])vertices.Clone(); position=(Vector3[])vertices.Clone(); velocity=new Vector3[vertices.Length];previous=new Vector3[vertices.Length];grabbed=new bool[vertices.Length];grabTarget=new Vector3[vertices.Length];grabCompliance=new float[vertices.Length];grabLambda=new Vector3[vertices.Length];inverseMass=(float[])masses.Clone();edges=(Edge[])constraints.Clone();lambda=new float[edges.Length];
            for(int i=0;i<Count;i++)if(!Finite(rest[i])||!Finite(inverseMass[i])||inverseMass[i]<0)throw new ArgumentException("Invalid vertex or inverse mass");
            foreach(var e in edges)if(e.A<0||e.B<0||e.A>=Count||e.B>=Count||e.A==e.B||!Finite(e.RestLength)||e.RestLength<=0||!Finite(e.Compliance)||e.Compliance<0||!Finite(e.StrainStiffening)||e.StrainStiffening<0||(rest[e.A]-rest[e.B]).sqrMagnitude==0)throw new ArgumentException("Invalid distance constraint");
        }
        internal TissueMotion CloneForTransaction()
        {
            var copy=new TissueMotion(rest,inverseMass,edges);copy.CopyStateFrom(this);return copy;
        }
        internal void CopyStateFrom(TissueMotion source)
        {
            if(source==null||source.Count!=Count||source.edges.Length!=edges.Length)throw new ArgumentException("Solver topology mismatch");
            Array.Copy(source.position,position,Count);Array.Copy(source.velocity,velocity,Count);Array.Copy(source.previous,previous,Count);Array.Copy(source.grabbed,grabbed,Count);Array.Copy(source.grabTarget,grabTarget,Count);Array.Copy(source.grabCompliance,grabCompliance,Count);Array.Copy(source.grabLambda,grabLambda,Count);Array.Copy(source.lambda,lambda,lambda.Length);
            void CopyOptional(ref Vector3[] destination,Vector3[] values){if(values==null){destination=null;return;}if(destination==null||destination.Length!=values.Length)destination=new Vector3[values.Length];Array.Copy(values,destination,values.Length);}
            CopyOptional(ref lastPosition,source.lastPosition);CopyOptional(ref lastVelocity,source.lastVelocity);CopyOptional(ref lastTarget,source.lastTarget);
        }
        public void Move(int index, Vector3 point)
        {
            if(index<0||index>=Count||inverseMass[index]==0||!Finite(point))throw new ArgumentException("Invalid movable vertex");
            position[index]=point;velocity[index]=Vector3.zero;
        }
        public void Grab(int index,Vector3 point)=>Grab(index,point,0);
        internal void Grab(int index,Vector3 point,float compliance)
        {if(index<0||index>=Count||inverseMass[index]==0||!Finite(point)||!Finite(compliance)||compliance<0)throw new ArgumentException("Invalid grab");grabbed[index]=true;grabTarget[index]=point;grabCompliance[index]=compliance;}
        public void Release(int index)
        {if(index<0||index>=Count)throw new ArgumentOutOfRangeException(nameof(index));grabbed[index]=false;velocity[index]=Vector3.zero;}
        public void Reset(){Array.Copy(rest,position,Count);Array.Clear(velocity,0,Count);Array.Clear(grabbed,0,Count);lastPosition=lastVelocity=lastTarget=null;}
        internal void RollbackLastStep()
        {if(lastPosition==null||lastVelocity==null||lastTarget==null)throw new InvalidOperationException("No tissue step to roll back");Array.Copy(lastPosition,position,Count);Array.Copy(lastVelocity,velocity,Count);Array.Copy(lastTarget,grabTarget,Count);lastPosition=lastVelocity=lastTarget=null;}
        void SolveEdges(float dt,int iterations)
        {
            Array.Clear(lambda,0,lambda.Length);Array.Clear(grabLambda,0,grabLambda.Length);
            for(int pass=0;pass<iterations;pass++)
            {for(int j=0;j<edges.Length;j++)
            {
                var e=edges[j];var delta=position[e.A]-position[e.B];float length=delta.magnitude;
                float wa=grabbed[e.A]&&grabCompliance[e.A]==0?0:inverseMass[e.A],wb=grabbed[e.B]&&grabCompliance[e.B]==0?0:inverseMass[e.B];float alpha=e.Compliance/(dt*dt);
                // Uncalibrated strain-stiffening visual proxy; fit to measured tissue before clinical use.
                if(e.StrainStiffening>0&&length>e.RestLength){double strain=(double)length/e.RestLength-1;alpha=(float)(alpha/(1+e.StrainStiffening*strain*strain));}
                float denominator=wa+wb+alpha;
                if(denominator==0)continue;float change=(-(length-e.RestLength)-alpha*lambda[j])/denominator;lambda[j]+=change;var direction=length==0?(rest[e.A]-rest[e.B]).normalized:delta/length;
                position[e.A]+=direction*(wa*change);position[e.B]-=direction*(wb*change);
            }
            for(int i=0;i<Count;i++)if(grabbed[i]&&grabCompliance[i]>0){float alpha=grabCompliance[i]/(dt*dt),weight=inverseMass[i];var change=(grabTarget[i]-position[i]-alpha*grabLambda[i])/(weight+alpha);grabLambda[i]+=change;position[i]+=weight*change;}
            }
        }
        // Experimental recovery interpolation: the resulting surface must still pass every contact and face guard.
        internal bool RecoverTowardRest(float fraction,float dt,int iterations)
        {
            if(lastPosition==null||fraction<=0||fraction>=1||!Finite(dt)||dt<=0||iterations<=0)return false;
            for(int i=0;i<Count;i++)if(grabbed[i])return false;
            for(int i=0;i<Count;i++)if(inverseMass[i]>0){position[i]=Vector3.Lerp(lastPosition[i],rest[i],fraction);velocity[i]=Vector3.zero;}
            SolveEdges(dt,iterations);for(int i=0;i<Count;i++)if(!Finite(position[i]))throw new ArithmeticException("Nonfinite released recovery");return true;
        }
        // Moves the current (accepted) positions toward rest by a fraction; unlike RecoverTowardRest it needs no rejected step to roll back from.
        internal bool RecoverCurrentTowardRest(float fraction,float dt,int iterations)
        {
            if(fraction<=0||fraction>=1||!Finite(dt)||dt<=0||iterations<=0)return false;
            for(int i=0;i<Count;i++)if(grabbed[i])return false;
            for(int i=0;i<Count;i++)if(inverseMass[i]>0){position[i]=Vector3.Lerp(position[i],rest[i],fraction);velocity[i]=Vector3.zero;}
            SolveEdges(dt,iterations);for(int i=0;i<Count;i++)if(!Finite(position[i]))throw new ArithmeticException("Nonfinite released recovery");return true;
        }
        internal void ProjectContactCorrection(Vector3 correction,float dt,int iterations)
        {
            if(lastPosition==null||!Finite(correction)||!Finite(dt)||dt<=0||iterations<=0)throw new ArgumentException("Invalid contact projection");
            for(int i=0;i<3;i++){if(inverseMass[i]<=0)throw new InvalidOperationException("Contact control is pinned");position[i]+=correction;if(grabbed[i])grabTarget[i]+=correction;velocity[i]=Vector3.zero;}
            SolveEdges(dt,iterations);for(int i=0;i<Count;i++)if(!Finite(position[i]))throw new ArithmeticException("Nonfinite contact projection");
        }
        public void Step(float dt,int iterations,Vector3 acceleration,float damping)=>Step(dt,iterations,acceleration,damping,false);
        internal void Step(float dt, int iterations, Vector3 acceleration, float damping, bool captureContactRollback)=>StepWithRecovery(dt,iterations,acceleration,damping,captureContactRollback,false);
        internal void StepWithRecovery(float dt, int iterations, Vector3 acceleration, float damping, bool captureContactRollback, bool smoothRecovery)
        {
            if(!Finite(dt)||dt<=0||iterations<=0||!Finite(acceleration)||!Finite(damping)||damping<0||damping>1)throw new ArgumentException("Invalid step inputs");
            var savedPosition=(Vector3[])position.Clone();var savedVelocity=(Vector3[])velocity.Clone();var savedTarget=captureContactRollback?(Vector3[])grabTarget.Clone():null;lastPosition=lastVelocity=lastTarget=null;
            try
            {
                for(int i=0;i<Count;i++)
                {previous[i]=position[i];if(inverseMass[i]==0||(grabbed[i]&&grabCompliance[i]==0)){position[i]=grabbed[i]?grabTarget[i]:rest[i];velocity[i]=Vector3.zero;}else{velocity[i]=(velocity[i]+acceleration*dt)*damping;position[i]+=velocity[i]*dt;}}
                SolveEdges(dt,iterations);
                // shortcut: this visual relaxation is not measured tissue viscosity; calibrate before clinical use.
                if(smoothRecovery&&damping<1)for(int i=0;i<Count;i++)if(inverseMass[i]>0&&!grabbed[i])position[i]=Vector3.Lerp(previous[i],position[i],1-damping);
                for(int i=0;i<Count;i++)
                {if(!Finite(position[i]))throw new ArithmeticException("Nonfinite tissue position");if(inverseMass[i]>0&&(!grabbed[i]||grabCompliance[i]>0))velocity[i]=(position[i]-previous[i])/dt;if(!Finite(velocity[i]))throw new ArithmeticException("Nonfinite tissue velocity");}
                if(captureContactRollback){lastPosition=savedPosition;lastVelocity=savedVelocity;lastTarget=savedTarget;}
            }
            catch{Array.Copy(savedPosition,position,Count);Array.Copy(savedVelocity,velocity,Count);throw;}
        }
    }
}
